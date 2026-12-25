import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { test } from 'node:test'
import { previewSyntheticCsv } from '../src/preview.mjs'

const parse = text => previewSyntheticCsv(new TextEncoder().encode(text))
const four = 'name,url,username,password'
const five = four + ',note'
const row = 'Demo,https://app.example/,demo-dev,SYNTHETIC-value'
const invalid = (s, code) => assert.throws(() => parse(s), { message: code })
test('accepts UTF-8 BOM, CRLF, and quoted comma, quote and multiline fields', () => {
  const csv = '\ufeff' + five + '\r\n"保管, ""sample""",https://app.example,demo-dev,"SYNTHETIC-a,\r\nb","line 1\r\nline 2"\r\n'
  assert.deepEqual(parse(csv), { count: 1, missingUsernameCount: 0 })
})
test('accepts LF, no final newline, and an empty username', () => {
  assert.deepEqual(parse(four + '\n' + row + '\nDemo,https://app.example,,SYNTHETIC-fake'), { count: 2, missingUsernameCount: 1 })
})
test('accepts a header-only fixture', () => {
  assert.deepEqual(parse(four + '\n'), { count: 0, missingUsernameCount: 0 })
})
test('counts decoded quotes at the field limit and resets after CRLF', () => {
  const note = '""'.repeat(16_384)
  const csv = five + '\r\n' + row + ',"' + note + '"\r\n' + row.replace('demo-dev', '""') + ','
  assert.deepEqual(parse(csv), { count: 2, missingUsernameCount: 1 })
  invalid(five + '\n' + row + ',"' + note + 'x"', 'FIELD_SIZE')
  invalid(four + '\n' + row.replace('demo-dev', '"demo-""dev"'), 'FIXTURE_ONLY')
})
test('allows no extra or duplicate columns', () => {
  invalid(five + ',name', 'COLUMN_COUNT')
  invalid(four + ',name', 'HEADER')
  invalid(four + '\n' + row + ',unexpected', 'COLUMN_COUNT')
  invalid(four + '\nDemo,https://app.example,demo-dev', 'COLUMN_COUNT')
})
test('refuses malformed quotes, lone CR and NUL', () => {
  invalid(four + '\n"Demo"x,' + row, 'CSV_SYNTAX')
  invalid(four + '\nDe"mo,' + row, 'CSV_SYNTAX')
  invalid(four + '\n"Demo', 'CSV_SYNTAX')
  invalid(four + '\r' + row, 'LINE_ENDING')
  invalid(four + '\n' + row + '\0', 'NUL_CHARACTER')
})
test('requires synthetic URL, username and password markers', () => {
  for (const r of [
    row.replace('app.example', 'app.invalid'),
    row.replace('app.example', 'app.example.invalid'),
    row.replace('demo-dev', 'not-a-demo-user'),
    row.replace('SYNTHETIC-value', 'not-a-demo-secret'),
    row.replace('https://', 'file://'),
  ]) invalid(four + '\n' + r, 'FIXTURE_ONLY')
})
test('rejects invalid UTF-8, oversized input, fields, and row count', () => {
  assert.throws(() => previewSyntheticCsv(new Uint8Array([0xc0, 0x80])), { message: 'INPUT_ENCODING' })
  assert.throws(() => previewSyntheticCsv(new Uint8Array(2 * 1024 * 1024 + 1)), { message: 'INPUT_SIZE' })
  invalid(four + '\n' + 'x'.repeat(16385) + ',a,b,c', 'FIELD_SIZE')
  invalid(four + '\n' + (row + '\n').repeat(10_001), 'ROW_LIMIT')
})
test('never echoes fixture fields or rejected input', () => {
  assert.equal(JSON.stringify(parse(four + '\n' + row)), '{"count":1,"missingUsernameCount":0}')
  let thrown
  try { parse(four + '\n' + row.replace('SYNTHETIC-value', 'REDACTION_SENTINEL')) } catch (error) { thrown = error }
  assert.equal(thrown?.message, 'FIXTURE_ONLY')
  assert.doesNotMatch(thrown.stack, /REDACTION_SENTINEL/)
})
test('demo rejects arguments and does not open arbitrary files', () => {
  const child = spawnSync(process.execPath, ['src/demo.mjs', 'NO_OPEN_SENTINEL.csv'], { encoding:'utf8' })
  assert.equal(child.status, 2)
  assert.equal(child.stdout, '')
  assert.doesNotMatch(child.stderr, /NO_OPEN_SENTINEL/)
  const demo = spawnSync(process.execPath, ['src/demo.mjs'], { encoding:'utf8', input: 'DO_NOT_READ_STDIN' })
  assert.equal(demo.status, 0)
  assert.equal(demo.stderr, '')
  assert.match(demo.stdout, /"count":2,"missingUsernameCount":1/)
  assert.doesNotMatch(demo.stdout, /demo-alex|SYNTHETIC-DEMO|DO_NOT_READ_STDIN/)
})
