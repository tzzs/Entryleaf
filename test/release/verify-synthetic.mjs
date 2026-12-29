// Independent format check for the two fixed records created by StorageChecks.cs.
// Accept neither arbitrary keys nor plaintext output options. Never log field contents.
import { createDecipheriv, pbkdf2Sync } from "node:crypto";
import { lstatSync, readFileSync } from "node:fs";
import { join } from "node:path";

function number(value) {
  const bytes = Buffer.alloc(4);
  bytes.writeInt32LE(value);
  return bytes;
}

function record(source, fields) {
  return [...fields.flatMap(value => [number(Buffer.byteLength(value)), Buffer.from(value)]), number(source)];
}

const expected = Buffer.concat([
  number(2),
  ...record(0, ["Garden", "https://garden.example/sign-in", "synthetic-user",
    "SYNTHETIC-chrome-value", "第一行\r\n第二行🌱"]),
  ...record(1, ["", "https://atlas.example/", "", "SYNTHETIC-edge-value", ""])
]);

function verify(directory) {
  const file = join(directory, "synthetic.elbackup");
  const info = lstatSync(file);
  if (!info.isFile() || info.size !== 52 + expected.length + 16) return false;
  const image = readFileSync(file);
  if (!image.subarray(0, 8).equals(Buffer.from("ENTRYBK1"))) return false;
  const key = pbkdf2Sync("SYNTHETIC-portable-passphrase", image.subarray(8, 40), 1_000_000, 32, "sha256");
  try {
    const aes = createDecipheriv("aes-256-gcm", key, image.subarray(40, 52), { authTagLength: 16 });
    aes.setAAD(image.subarray(0, 52));
    aes.setAuthTag(image.subarray(-16));
    const plain = Buffer.concat([aes.update(image.subarray(52, -16)), aes.final()]);
    try { return plain.equals(expected); }
    finally { plain.fill(0); }
  } finally {
    key.fill(0);
  }
}

let ok = false;
try { ok = process.argv.length === 3 && verify(process.argv[2]); }
catch { /* Fixed diagnostic for unexpected files and authentication failures. */ }
if (!ok) {
  console.error("FAIL | generated backup incompatible with Node crypto");
  process.exitCode = 1;
} else {
  console.log("PASS | Node crypto authenticated .NET backup and verified all fields");
}
