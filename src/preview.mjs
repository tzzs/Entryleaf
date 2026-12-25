const MaxBytes = 2 * 1024 * 1024
const MaxRows = 10_000
const MaxColumns = 5
const MaxField = 16_384
const layouts = [
  ["name", "url", "username", "password"],
  ["name", "url", "username", "password", "note"],
]

function reject(code) {
  throw new Error(code)
}

// Prototype: aggregate-only analysis, never an importer or storage API.
export function previewSyntheticCsv(bytes) {
  if (!(bytes instanceof Uint8Array)) reject('INPUT_TYPE')
  if (bytes.byteLength > MaxBytes) reject('INPUT_SIZE')
  let csv
  try {
    csv = new TextDecoder('utf-8', { fatal: true }).decode(bytes)
  } catch {
    reject('INPUT_ENCODING')
  }

  let count = 0
  let missingUsernameCount = 0
  let width
  let row = []
  let start = 0
  let length = 0
  // 0: blank field, 1: unquoted value, 2: quoted field, 3: after closing quote.
  let state = 0
  const endField = end => {
    if (row.length >= MaxColumns) reject('COLUMN_COUNT')
    // Count decoded characters while scanning. Only doubled quotes need a copy.
    const value = csv.slice(start, state === 3 ? end - 1 : end)
    row.push(value.length === length ? value : value.replaceAll('""', '"'))
    start = end + 1
    length = 0
    state = 0
  }
  const endRow = end => {
    endField(end)
    if (width === undefined) {
      if (!layouts.some(h => h.length === row.length && h.every((v, i) => v === row[i]))) reject('HEADER')
      width = row.length
    } else {
      if (row.length !== width) reject('COLUMN_COUNT')
      if (++count > MaxRows) reject('ROW_LIMIT')
      const [, url, username, samplePassword] = row
      // Only small, deliberately artificial examples. Anything else fails closed.
      if (!/^https:\/\/[a-z0-9](?:[a-z0-9\-]{0,61}[a-z0-9])?\.example\/?$/i.test(url)
          || (username !== '' && !/^demo-[a-z0-9_-]+$/i.test(username))
          || !samplePassword.startsWith('SYNTHETIC-')) reject('FIXTURE_ONLY')
      if (!username) missingUsernameCount++
    }
    row.length = 0
  }

  for (let i = 0; i < csv.length; i++) {
    const c = csv[i]
    if (c === '\0') reject('NUL_CHARACTER')
    if (state === 2) {
      if (c === '"' && csv[i + 1] !== '"') {
        state = 3
        continue
      }
      if (c === '"') i++
      if (++length > MaxField) reject('FIELD_SIZE')
    } else if (c === ',') {
      endField(i)
    } else if (c === '\n' || c === '\r') {
      if (c === '\r' && csv[i + 1] !== '\n') reject('LINE_ENDING')
      endRow(i)
      if (c === '\r') {
        i++
        start++
      }
    } else if (state === 3) {
      reject('CSV_SYNTAX')
    } else if (c === '"' && state === 0) {
      state = 2
      start = i + 1
    } else {
      if (c === '"') reject('CSV_SYNTAX')
      state = 1
      if (++length > MaxField) reject('FIELD_SIZE')
    }
  }
  if (state === 2) reject('CSV_SYNTAX')
  if (row.length || state !== 0) endRow(csv.length)
  if (width === undefined) reject('HEADER')
  return Object.freeze({ count, missingUsernameCount })
}
