import type { Fault } from "./protocol.js";

export type Failure = {
  code: Fault;
  retryable: boolean;
  exceptionType?: string;
  cause?: string;
  httpStatus?: number;
  webSocketCode?: number;
  retryAfterSeconds?: number;
};

const knownTypes = new Set([
  "UserNotFound", "UserOffline", "TikTokRequestError", "SocketOpenFailed", "ReconnectFailed",
  "SocketError", "SocketOpenError", "SocketCloseError", "TypeError", "RangeError", "Error",
  "AbortError", "TimeoutError", "AggregateError", "DependencyError", "NormalizationError"
]);
const transportCodes: Readonly<Record<string, [Fault, boolean]>> = {
  EAI_AGAIN: ["dns", true], ENOTFOUND: ["dns", false],
  ETIMEDOUT: ["timeout", true], UND_ERR_CONNECT_TIMEOUT: ["timeout", true],
  UND_ERR_HEADERS_TIMEOUT: ["timeout", true], UND_ERR_BODY_TIMEOUT: ["timeout", true],
  ECONNRESET: ["network", true], ECONNREFUSED: ["network", true], ECONNABORTED: ["network", true],
  ENETDOWN: ["network", true], ENETUNREACH: ["network", true], EHOSTUNREACH: ["network", true],
  EPIPE: ["network", true], UND_ERR_SOCKET: ["network", true],
  CERT_HAS_EXPIRED: ["tls", false], CERT_NOT_YET_VALID: ["tls", false],
  DEPTH_ZERO_SELF_SIGNED_CERT: ["tls", false], SELF_SIGNED_CERT_IN_CHAIN: ["tls", false],
  UNABLE_TO_VERIFY_LEAF_SIGNATURE: ["tls", false], UNABLE_TO_GET_ISSUER_CERT_LOCALLY: ["tls", false],
  ERR_TLS_CERT_ALTNAME_INVALID: ["tls", false], ERR_SSL_WRONG_VERSION_NUMBER: ["tls", false],
  ERR_TLS_HANDSHAKE_TIMEOUT: ["timeout", true],
  ERR_MODULE_NOT_FOUND: ["dependency", false], MODULE_NOT_FOUND: ["dependency", false],
  ERR_PACKAGE_PATH_NOT_EXPORTED: ["dependency", false]
};

type Evidence = {
  transportError?: unknown; status?: number; retryAfter?: string | null; closeCode?: number; opened?: boolean;
};

function detailsOf(error: unknown): Record<string, unknown>[] {
  const queue: unknown[] = [error];
  const seen = new Set<object>();
  const details: Record<string, unknown>[] = [];
  for (let i = 0; i < queue.length && i < 32; i++) {
    const value = queue[i];
    if (!value || typeof value !== "object" || seen.has(value)) continue;
    seen.add(value);
    const detail = value as Record<string, unknown>;
    details.push(detail);
    queue.push(detail.cause, detail.error, detail.defect, detail.reason);
    for (const members of [detail.errors, detail.reasons]) {
      if (Array.isArray(members)) queue.push(...members.slice(0, 8));
    }
  }
  return details;
}

function boundedCode(value: unknown, min: number, max: number): number | undefined {
  return typeof value === "number" && Number.isInteger(value) && value >= min && value <= max ? value : undefined;
}

/** A long or malformed Retry-After must never shorten a wait chosen by the server. */
export function retryAfter(value: string | null | undefined, now = Date.now()): number | undefined {
  if (!value) return undefined;
  const text = value.trim();
  if (/^\d+$/.test(text)) return Number(text);
  if (!/^[A-Z][a-z]{2}, \d{2} [A-Z][a-z]{2} \d{4} \d{2}:\d{2}:\d{2} GMT$/.test(text)) return undefined;
  const expiry = Date.parse(text);
  if (Number.isFinite(expiry)) return Math.max(0, Math.ceil((expiry - now) / 1000));
  return undefined;
}

export function describeFailure(error: unknown, evidence: Evidence = {}): Failure {
  const details = detailsOf({ error, cause: evidence.transportError });
  const types = details.flatMap(item => [item._tag, item.name])
    .filter((value): value is string => typeof value === "string" && knownTypes.has(value));
  const type = types.find(value => value !== "Error") ?? types[0];
  const messages = details.flatMap(item => typeof item.message === "string" ? [item.message.slice(0, 4000)] : []);
  const statuses = [evidence.status, ...details.flatMap(item => [item.status, item.statusCode])]
    .map(value => boundedCode(value, 100, 599)).filter(value => value !== undefined);
  const denied = statuses.find(value => value === 401 || value === 403 || value === 451);
  const httpStatus = statuses.includes(429) ? 429 : denied ?? statuses.find(value => value >= 400) ?? statuses[0];
  const webSocketCode = boundedCode(evidence.closeCode, 1000, 4999);
  const delay = retryAfter(evidence.retryAfter);
  const make = (code: Fault, retryable = false, cause?: string): Failure => ({
    code, retryable: retryable && (delay === undefined || delay <= 86_400), exceptionType: type, cause,
    httpStatus, webSocketCode,
    retryAfterSeconds: delay !== undefined && delay <= 86_400 ? delay : undefined
  });

  if (statuses.includes(429) || details.some(item => item.rateLimited === true))
    return make("rateLimit", false, "rateLimited");
  if (denied !== undefined)
    return make("access", false, "httpDenied");
  if (webSocketCode === 1008) return make("restricted", false, "socketPolicy");
  if (types.includes("UserOffline")) return make("offline", false, "roomOffline");
  if (types.includes("UserNotFound")) return make("invalidAccount", false, "accountNotVisible");

  // Match only known provider templates. Never store the original exception message.
  if (types.includes("TikTokRequestError") && messages.some(message =>
    /^TikTok did not issue a ttwid cookie \(HTTP \d{3}\)$/.test(message)) &&
    (httpStatus === undefined || httpStatus < 400))
    return make("incompatible", false, "sessionUnavailable");
  if (httpStatus === 408 || httpStatus === 504) return make("timeout", true, "httpTimeout");
  if (httpStatus === 500 || httpStatus === 502 || httpStatus === 503)
    return make("unavailable", true, "httpUnavailable");
  if (httpStatus !== undefined && httpStatus >= 400) return make("http", false, "httpFailure");

  for (const item of details) {
    const code = item.code;
    if (typeof code === "string" && Object.hasOwn(transportCodes, code)) {
      const [fault, transient] = transportCodes[code];
      return make(fault, transient, code);
    }
  }

  if (types.includes("TimeoutError") || types.includes("SocketOpenError") &&
      details.some(item => item.kind === "Timeout") ||
      types.includes("TikTokRequestError") &&
      messages.some(message => /^(Room lookup|Device cookie request) timed out$/.test(message)) ||
      types.includes("SocketOpenFailed") && messages.some(message => /timed out during Open|opening timed out/i.test(message)))
    return make("timeout", true, "operationTimeout");

  if (types.includes("TikTokRequestError") && messages.some(message =>
    /^Room lookup returned (invalid JSON|no user data)$/.test(message)))
    return make("incompatible", false, "roomResponseInvalid");

  if (types.includes("NormalizationError")) return make("internal", false, "normalizationFailed");
  if (types.includes("DependencyError")) return make("dependency", false, "dependencyLoadFailed");
  if (webSocketCode === 1011 || webSocketCode === 1012 || webSocketCode === 1013 || webSocketCode === 1014)
    return make("webSocket", true, "socketTemporary");
  if (evidence.opened && (webSocketCode === 1006 || httpStatus === 101))
    return make("network", true, "socketInterrupted");
  if (types.some(value => ["SocketOpenFailed", "SocketError", "ReconnectFailed"].includes(value)) || webSocketCode !== undefined)
    return make("webSocket", false, "socketUnconfirmed");
  return make(types.some(value => value === "TypeError" || value === "RangeError") ? "internal" : "unknown", false, "unclassified");
}
