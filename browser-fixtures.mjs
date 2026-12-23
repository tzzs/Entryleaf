import { existsSync, lstatSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'

const args = process.argv.slice(2)
const batch = args.includes('--batch')
if (args.some(arg => !['--quoted', '--batch', '--check'].includes(arg)) ||
    (batch && args.includes('--quoted')) || new Set(args).size !== args.length) {
  console.error('Usage: node browser-fixtures.mjs [--quoted | --batch] [--check]')
  process.exit(2)
}
const quoted = args.includes('--quoted')
const checkOnly = args.includes('--check')
const base = new URL('./samples/', import.meta.url)
const directory = batch ? new URL('batch/', base) : quoted ? new URL('quoted/', base) : base
const header = 'name,url,username,password'
const prefix = 'garden.example,https://garden.example/,demo-'

// These are generated CSV parser fixtures, never sourced from browser profiles.
// Quoted variants differ from the baseline in byte representation only.
function batchCsv(chrome) {
  const rows = chrome
    ? ['garden luna', 'garden milo', 'atlas luna', 'atlas noah', 'studio lyra', 'studio echo']
    : ['garden luna', 'garden sage', 'atlas luna', 'atlas iris', 'studio echo', 'studio luna']
  const records = rows.map(pair => {
    const [site, user] = pair.split(' ')
    const suffix = !chrome && pair === 'garden luna' ? '-EDGE' : ''
    const password = 'SYNTHETIC-' + site.toUpperCase() + '-' + user.toUpperCase() + suffix
    const host = site + '.example'
    return [host, 'https://' + host, 'demo-' + user, password].join(',') + (chrome ? ',' : '')
  })
  return [header + (chrome ? ',note' : ''), ...records, ''].join('\r\n')
}

const records = batch ? [
  ['chrome.batch.csv', batchCsv(true)],
  ['edge.batch.csv', batchCsv(false)]
] : quoted ? [
  ['chrome.demo.csv', '"name","url","username","password","note"\r\n' +
    '"garden.example","https://garden.example/","demo-chrome","SYNTHETIC-CHROME",""\r\n'],
  ['edge.demo.csv', '\uFEFF' + header + '\n' +
    'garden.example,"https://garden.example/","demo-edge","SYNTHETIC-EDGE"']
] : [
  ['chrome.demo.csv', header + ',note\r\n' + prefix + 'chrome,SYNTHETIC-CHROME,\r\n'],
  ['edge.demo.csv', header + '\r\n' + prefix + 'edge,SYNTHETIC-EDGE\r\n']
]

function ensureDirectory(path) {
  if (!checkOnly && !existsSync(path)) mkdirSync(path)
  const info = lstatSync(path)
  if (!info.isDirectory() || info.isSymbolicLink()) throw new Error('UNSAFE_DIRECTORY')
}

try {
  ensureDirectory(base)
  if (quoted || batch) ensureDirectory(directory)
  const files = records.map(([name, content]) => [new URL(name, directory), Buffer.from(content, 'utf8')])
  if (!checkOnly) {
    if (files.some(([path]) => existsSync(path))) throw new Error('EXISTS')
    for (const [path, bytes] of files) writeFileSync(path, bytes, { flag: 'wx' })
  }
  for (const [path, bytes] of files) {
    const info = lstatSync(path)
    if (!info.isFile() || info.isSymbolicLink() || info.nlink !== 1 ||
        info.size !== bytes.length || !readFileSync(path).equals(bytes)) throw new Error('MISMATCH')
  }
  console.log(batch
    ? 'Batch CSV bytes verified. Chrome and Edge each contain 6 synthetic entries across 3 sites.'
    : quoted
    ? 'Generated CSV bytes verified: Chrome 5 columns, quoted, UTF-8 CRLF. Edge 4 columns, mixed quotes, UTF-8 BOM LF, no final newline.'
    : 'Baseline generated CSV bytes verified.')
} catch {
  console.error('Generated CSV check failed. Existing files are never overwritten.')
  process.exitCode = 1
}
