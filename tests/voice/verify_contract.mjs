import { spawn } from "node:child_process";
import { readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import { randomUUID } from "node:crypto";
import { createInterface } from "node:readline";
import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import assert from "node:assert/strict";

const requireConnector = createRequire(new URL("../../services/tiktok-connector/package.json", import.meta.url));
const { Ajv } = requireConnector("ajv");
const modelSchema = JSON.parse(await readFile("contracts/voice-ipc-v1.schema.json", "utf8"));
const valid = new Ajv().compile(modelSchema);
const work = await mkdtemp(join(tmpdir(), "zarek-contract-"));
const [python, service, manifest, models] = process.argv.slice(2);
const proc = spawn(python, ["-E", "-s", "-B", "-u", service, "--manifest", manifest, "--models", models,
  "--output", work], { windowsHide: true, stdio: ["pipe", "pipe", "inherit"] });
const lines = createInterface({ input: proc.stdout })[Symbol.asyncIterator]();
const close = new Promise(resolve => proc.once("close", resolve));
const timer = setTimeout(() => proc.kill(), 35000);

async function request(op, args) {
  const id = randomUUID().replaceAll("-", "");
  const packet = { v: 1, id, op, args };
  assert.equal(valid(packet), true, JSON.stringify(valid.errors));
  proc.stdin.write(JSON.stringify(packet) + "\n");
  const response = JSON.parse((await lines.next()).value);
  assert.equal(valid(response), true, JSON.stringify(valid.errors));
  assert.equal(response.id, id);
  return response;
}

try {
  assert.equal((await request("initialize", {})).ok, true);
  assert.ok((await request("listVoices", {})).result.length >= 6);
  proc.stdin.write('{"v":3}\n');
  const error = JSON.parse((await lines.next()).value);
  assert.equal(valid(error), true);
  assert.equal(error.ok, false);
  const wav = await request("synthesize", { voiceId: "kokoro.ef_dora", mode: "auto", speed: 1, text: "¡Hola, Zarek!" });
  assert.equal(wav.ok, true);
  assert.equal((await readFile(join(work, wav.id + ".wav"))).subarray(0, 4).toString(), "RIFF");
  assert.equal((await request("shutdown", {})).ok, true);
  assert.equal(await close, 0);
  console.log("PASS: solicitudes/respuestas IPC, rechazo de versión, WAV y cierre");
} finally {
  clearTimeout(timer);
  if (proc.exitCode === null) { proc.kill(); await close; }
  await rm(work, { force: true, recursive: true });
}
