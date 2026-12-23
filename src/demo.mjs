import { previewSyntheticCsv } from './preview.mjs'

if (process.argv.length > 2) {
  console.error('Synthetic demo only. This program does not accept any user files or arguments.')
  process.exitCode = 2
} else {
  const sample = [
    'name,url,username,password,note',
    '"Sample, One",https://mail.example/,demo-alex,"SYNTHETIC-NOT-A-PASSWORD","Quoted ""sample"" note"',
    'Sample Two,https://calendar.example,,SYNTHETIC-DEMO,',
  ].join('\r\n')
  const result = previewSyntheticCsv(new TextEncoder().encode(sample))
  console.log('Synthetic preview only. No real password files were opened.')
  console.log(JSON.stringify(result))
}
