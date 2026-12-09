import { useState } from 'react'
import { createRoot } from 'react-dom/client'
import { Modal } from '../../src/renderer/src/components/Modal'

function Fixture() {
  const [open, setOpen] = useState(false)
  const [nested, setNested] = useState(false)
  const fa = document.documentElement.lang === 'fa'
  return <main>
    <h1>Isolated Baran modal fixture</h1>
    <button id="open-modal" onClick={() => setOpen(true)}>Open fixture</button>
    <button id="outside-secondary">Background action</button>
    <Modal open={open} onClose={() => setOpen(false)} width={500}>
      <section style={{padding:30}}>
        <h2>{fa ? 'تنظیمات دانلود' : 'Download settings'}</h2>
        <label htmlFor="inside-name">{fa ? 'نام فایل' : 'File name'}</label>
        <input id="inside-name" defaultValue={fa ? 'آرشیو.zip' : 'archive.zip'} />
        <label htmlFor="inside-code">SHA-256</label>
        <input id="inside-code" dir="ltr" defaultValue="abcdef0123456789" />
        <button id="open-nested" onClick={() => setNested(true)}>{fa ? 'پنجرهٔ دوم' : 'Nested dialog'}</button>
        <button id="inside-last" onClick={() => setOpen(false)}>{fa ? 'تأیید' : 'Confirm'}</button>
        <Modal open={nested} onClose={() => setNested(false)} width={400}>
          <section style={{padding:30}}>
            <h2>{fa ? 'تأیید نهایی' : 'Final confirmation'}</h2>
            <input id="nested-field" aria-label="Nested value" />
            <button id="nested-last" onClick={() => setNested(false)}>Done</button>
          </section>
        </Modal>
      </section>
    </Modal>
  </main>
}

createRoot(document.getElementById('root')!).render(<Fixture />)
