import { randomUUID } from "node:crypto";
import { channel } from "node:diagnostics_channel";
import { Cause, Effect, Layer } from "effect";
import * as FetchHttpClient from "effect/http/FetchHttpClient";
import * as Socket from "effect/socket/Socket";
import { LiveConnection, TikTokRequestError, TikTokWeb } from "tiklive/core";
import { describeFailure, type Failure } from "./failures.js";
import { connectorVersion, type Fault, type Send, type Session, type Stage, type Diagnostic } from "./protocol.js";

const handshakeHeaders = channel("undici:request:headers");

function retryHeader(value: unknown): string | undefined {
  if (!Array.isArray(value)) return undefined;
  for (let index = 0; index + 1 < value.length; index += 2) {
    const name = value[index];
    const header = value[index + 1];
    if (Buffer.isBuffer(name) && name.toString("ascii").toLowerCase() === "retry-after" && Buffer.isBuffer(header))
      return header.toString("ascii");
  }
  return undefined;
}

export class ConnectionTrace {
  stage: Stage = "validateUser";
  private readonly started = performance.now();
  private status: number | undefined;
  private retryAfter: string | null | undefined;
  private closeCode: number | undefined;
  private transportError: unknown;
  private blocked: Failure | undefined;
  private opened = false;
  private socket = 0;
  private pending = Promise.resolve();

  constructor(private readonly session: Session, private readonly send: Send) {}

  move(stage: Stage): Promise<void> {
    this.stage = stage;
    this.pending = this.pending.then(() => this.send({ kind: "progress", stage }));
    // Low-level observers have synchronous callbacks. Propagate pipe failure when runReal awaits the queue.
    void this.pending.catch(() => undefined);
    return this.pending;
  }

  failure(error: unknown): Failure {
    const classified = describeFailure(error, { transportError: this.transportError,
      status: this.status, retryAfter: this.retryAfter, closeCode: this.closeCode, opened: this.opened });
    return this.blocked ? { ...this.blocked, exceptionType: this.blocked.exceptionType ?? classified.exceptionType } : classified;
  }

  diagnostic(failure: Failure): Diagnostic {
    const { code, retryable: _retryable, ...fields } = failure;
    return { ...fields, id: randomUUID(), at: new Date().toISOString(), stage: this.stage, fault: code,
      nodeVersion: process.version, connectorVersion, attempt: this.session.attempt + 1,
      elapsedMs: Math.min(2_147_483_647, Math.round(performance.now() - this.started)) };
  }

  private resetTransport(): void {
    this.status = undefined;
    this.retryAfter = undefined;
    this.closeCode = undefined;
    this.transportError = undefined;
    this.opened = false;
  }

  private keepTransportFailure(error: unknown): void {
    const failure = this.failure(error);
    if ((failure.httpStatus !== undefined && failure.httpStatus >= 400) || failure.code === "restricted" ||
      failure.code === "rateLimit" || failure.code === "tls")
      this.blocked = failure;
  }

  private readonly fetch: typeof fetch = async (input, init) => {
    // The controller owns retries and must observe Retry-After before another request.
    if (this.blocked) throw new Error("Terminal transport diagnosis");
    this.resetTransport();
    try {
      const response = await globalThis.fetch(input, init);
      this.status = response.status;
      this.retryAfter = response.headers.get("retry-after");
      this.keepTransportFailure(undefined);
      return response;
    } catch (error) {
      this.transportError = error;
      this.keepTransportFailure(error);
      throw error;
    }
  };

  private readonly observeHeaders = (value: unknown): void => {
    if (this.stage !== "webSocket" || !value || typeof value !== "object") return;
    const data = value as { request?: { origin?: string; upgrade?: string };
      response?: { statusCode?: number; headers?: unknown } };
    if (data.request?.upgrade !== "websocket" || typeof data.request.origin !== "string" ||
        typeof data.response?.statusCode !== "number") return;
    // Only observe the active provider's upgrade. Never inspect its cookies, URL path, or response body.
    const provider = /^(?:https|wss):\/\/[a-z0-9.-]+\.tiktok\.com(?::443)?$/i;
    if (!provider.test(data.request.origin)) return;
    this.status = data.response.statusCode;
    this.retryAfter = retryHeader(data.response.headers);
    this.keepTransportFailure(undefined);
  };

  close(): void { handshakeHeaders.unsubscribe(this.observeHeaders); }

  layer(injected?: ReturnType<typeof LiveConnection.layer>): ReturnType<typeof LiveConnection.layer> {
    if (!injected) handshakeHeaders.subscribe(this.observeHeaders);
    const base = injected ?? Layer.merge(LiveConnection.layerWebSocketGlobal,
      TikTokWeb.layerWith().pipe(Layer.provide(FetchHttpClient.layer),
        Layer.provide(Layer.succeed(FetchHttpClient.Fetch, this.fetch))));
    const web = Layer.effect(TikTokWeb.TikTokWeb, TikTokWeb.TikTokWeb.pipe(Effect.map(service => ({
      ...service,
      getRoomStatus: (username: string) => Effect.sync(() => { void this.move("resolveProfile"); }).pipe(
        Effect.andThen(service.getRoomStatus(username)),
        Effect.tap(room => Effect.promise(async () => {
          await this.move("checkLive");
          if (room.isLive) await this.move("resolveRoom");
        }))),
      getTtwid: (options?: { refresh?: boolean }) => Effect.suspend(() => {
        if (this.blocked) return Effect.fail(new TikTokRequestError({
          message: "Terminal transport diagnosis", status: this.blocked.httpStatus
        }));
        void this.move("prepareConnection");
        return service.getTtwid(options);
      })
    })))).pipe(Layer.provide(base));
    const sockets = Layer.effect(Socket.WebSocketConstructor, Socket.WebSocketConstructor.pipe(
      Effect.map(create => (url: string, options?: Socket.WebSocketConstructorOptions) => {
        // Let the desktop handle known HTTP failures and its Retry-After before another request.
        if (this.blocked) throw new Error("Terminal transport diagnosis");
        this.resetTransport();
        void this.move("webSocket");
        const id = ++this.socket;
        let ws: Socket.WebSocketLike;
        try { ws = create(url, options); }
        catch (error) { this.transportError = error; this.keepTransportFailure(error); throw error; }
        ws.addEventListener("open", () => { if (id === this.socket) this.opened = true; }, { once: true });
        ws.addEventListener("error", event => {
          if (id !== this.socket) return;
          this.transportError = (event as { error?: unknown }).error;
          this.keepTransportFailure(this.transportError);
        }, { once: true });
        ws.addEventListener("close", event => {
          if (id !== this.socket || event.code === 1000) return;
          this.closeCode = event.code;
          this.keepTransportFailure(undefined);
        }, { once: true });
        return ws;
      }))).pipe(Layer.provide(base));
    return Layer.merge(web, sockets);
  }

  async report(error: unknown, fallback?: Fault): Promise<void> {
    await this.pending;
    let failure = this.failure(error);
    if (fallback && failure.code === "unknown") failure = { ...failure, code: fallback, retryable: fallback === "network" };
    const diagnostic = this.diagnostic(failure);
    process.stderr.write(JSON.stringify({ v: 1, kind: "diagnostic", diagnostic }) + "\n");
    await this.send({ kind: "status", state: failure.code === "offline" ? "offline" : "error",
      code: failure.code, retryable: failure.retryable, retryAfterSeconds: failure.retryAfterSeconds, diagnostic });
  }
}

export function failureReasons(cause: Cause.Cause<unknown>): unknown[] {
  return cause.reasons.flatMap((reason): unknown[] => {
    if (Cause.isFailReason(reason)) return [reason.error];
    if (Cause.isDieReason(reason)) return [reason.defect];
    return [];
  });
}
