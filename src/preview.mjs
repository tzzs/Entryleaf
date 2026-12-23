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
  let field = ''
  // 0: blank field, 1: unquoted value, 2: quoted field, 3: after closing quote.
  let state = 0
  const append = ch => {
    if (field.length >= MaxField) reject('FIELD_SIZE')
    field += ch
  }
  const endField = () => {
    if (row.length >= MaxColumns) reject('COLUMN_COUNT')
    row.push(field)
    field = ''
    state = 0
  }
  const endRow = () => {
    endField()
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
    row = []
  }

  for (let i = 0; i < csv.length; i++) {
    const c = csv[i]
    if (c === '\0') reject('NUL_CHARACTER')
    if (state === 2) {
      if (c === '"') {
        if (csv[i + 1] === '"') {
          append(c)
          i++
        } else {
          state = 3
        }
      } else {
        append(c)
      }
    } else if (c === ',') {
      endField()
    } else if (c === '\n' || c === '\r') {
      if (c === '\r' && csv[++i] !== '\n') reject('LINE_ENDING')
      endRow()
    } else if (state === 3) {
      reject('CSV_SYNTAX')
    } else if (c === '"' && state === 0) {
      state = 2
    } else {
      if (c === '"') reject('CSV_SYNTAX')
      state = 1
      append(c)
    }
  }
  if (state === 2) reject('CSV_SYNTAX')
  if (row.length || state !== 0) endRow()
  if (width === undefined) reject('HEADER')
  return Object.freeze({ count, missingUsernameCount })
}
