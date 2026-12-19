import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { createHash, randomUUID } from "node:crypto";
import { mkdtemp, readFile, readdir, rmdir, unlink } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { createInterface } from "node:readline";

const [python, service, manifest, models, renderFlag] = process.argv.slice(2);
assert.ok(python && service && manifest && models, "Supply absolute Python, service, manifest and model paths.");
const directory = await mkdtemp(join(tmpdir(), "zarek-qwen-contract-"));
const child = spawn(python, ["-E", "-s", "-B", "-u", service, "--manifest", manifest, "--models", models,
  "--output", directory], { windowsHide: true, stdio: ["pipe", "pipe", "inherit"] });
const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
const closed = new Promise((resolve, reject) => {
  child.once("close", resolve);
  child.once("error", reject);
});
const deadline = setTimeout(() => child.kill(), 240_000);

async function call(op, args = {}) {
  const id = randomUUID().replaceAll("-", "");
  child.stdin.write(JSON.stringify({ v: 1, id, op, args }) + "\n");
  const line = await lines.next();
  assert.equal(line.done, false, "The worker exited without a reply");
  const reply = JSON.parse(line.value);
  assert.equal(reply.v, 1);
  assert.equal(reply.id, id);
  return reply;
}

try {
  const capabilities = await call("initialize");
  assert.equal(capabilities.ok, true);
  assert.ok(capabilities.result.providers.includes("CUDA"));
  const reply = await call("listVoices");
  const installed = reply.result.filter(voice => voice.installed);
  assert.ok(installed.length > 1, "The preparation probe must validate two different voices");
  const voices = installed.slice(0, 2);
  const digests = [];
  for (const voice of voices) {
    const args = { voiceId: voice.id, mode: "gpu" };
    const identity = await call("voiceIdentity", args);
    assert.deepEqual(identity.result, { model: voice.model, revision: voice.revision });
    if (renderFlag === "--render") {
      const audio = await call("synthesize", { ...args, speed: 1, text: "¡Buenas, Sol! ¿Ganamos la ronda?" });
      assert.equal(audio.ok, true, audio.error);
      assert.equal(audio.result.voiceId, voice.id);
      assert.equal(audio.result.engine, "qwen3-tts");
      assert.equal(audio.result.provider, "CUDA");
      assert.equal(audio.result.model, voice.model);
      assert.equal(audio.result.revision, voice.revision);
      const wav = await readFile(join(directory, audio.id + ".wav"));
      assert.equal(wav.subarray(0, 4).toString(), "RIFF");
      assert.equal(wav.readUInt32LE(24), 24000);
      assert.equal(wav.length, audio.result.bytes);
      digests.push(createHash("sha256").update(wav).digest("hex"));
    }
  }
  if (renderFlag === "--render") {
    assert.notEqual(digests[0], digests[1]);
  }
  assert.equal((await call("loadVoice", { voiceId: "qwen3.no-instalada", mode: "gpu" })).error, "voice_unavailable");
  assert.equal((await call("shutdown")).ok, true);
  assert.equal(await closed, 0);
  const suffix = digests.length ? ", WAV diferentes" : "";
  console.log("PASS: Qwen CUDA, identificación de dos voces validadas, rechazo y cierre" + suffix);
} finally {
  clearTimeout(deadline);
  if (child.exitCode === null && child.signalCode === null) {
    child.kill();
    await closed;
  }
  for (const filename of await readdir(directory)) {
    if (/^[a-f0-9]{32}\.(wav|part)$/.test(filename)) {
      await unlink(join(directory, filename));
    }
  }
  await rmdir(directory);
}
