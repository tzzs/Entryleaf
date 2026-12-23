import { writeFileSync } from 'node:fs'

const rows = [
  'name,url,username,password,note',
  'Garden,https://garden.example/,demo-iris,SYNTHETIC-ONE,"comma, ""quote""\r\nsecond line"',
  'Garden,https://garden.example,demo-fern,SYNTHETIC-TWO,',
  'Garden,https://garden.example,demo-iris,SYNTHETIC-THREE,duplicate',
  'Garden,https://garden.example,,SYNTHETIC-FOUR,missing username',
]
writeFileSync(new URL('./garden.synthetic.csv', import.meta.url), '\uFEFF' + rows.join('\r\n'), { flag: 'wx' })
