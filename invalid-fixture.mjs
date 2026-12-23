import { writeFileSync } from 'node:fs'

// A valid row followed by an invalid formula-like account. No spreadsheet execution.
const data = [
  'name,url,username,password',
  'Garden,https://garden.example,demo-first,SYNTHETIC-FIRST',
  'Garden,https://garden.example,=1+1,SYNTHETIC-INVALID'
]
writeFileSync(new URL('./invalid.synthetic.csv', import.meta.url), data.join('\r\n'), { flag: 'wx' })
