import { useEffect, useId, useRef, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { X } from 'lucide-react'
import { cn } from '../lib/format'

export function Modal({
  open,
  onClose,
  children,
  width = 760,
  className,
  hideClose = false,
  label
}: {
  open: boolean
  onClose: () => void
  children: ReactNode
  width?: number
  className?: string
  hideClose?: boolean
  label?: string
}): React.JSX.Element | null {
  const dialog = useRef<HTMLDialogElement>(null)
  const headingId = useId()
  const fa = document.documentElement.lang === 'fa'
  useEffect(() => {
    const node = dialog.current
    if (!open || !node) return
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    const heading = node.querySelector<HTMLElement>('h1, h2, h3, [data-dialog-title]')
    if (heading) {
      if (!heading.id) heading.id = headingId
      node.setAttribute('aria-labelledby', heading.id)
    }
    // Native modal dialogs keep Tab focus inside the topmost dialog, make
    // the rest of the document inert, and restore focus on close.
    if (!node.open) node.showModal()
    return () => {
      if (node.open) node.close()
      if (previous?.isConnected && !previous.closest('[inert]')) previous.focus({ preventScroll: true })
    }
  }, [open, headingId])

  if (!open) return null

  return createPortal(
    <dialog
      ref={dialog}
      aria-modal="true"
      aria-label={label || (fa ? 'پنجرهٔ گفتگو' : 'Dialog')}
      className="modal-backdrop anim-fade fixed inset-0 z-[70] place-items-center p-5"
      onCancel={(event) => { event.stopPropagation(); event.preventDefault(); onClose() }}
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose()
      }}
    >
      <div
        className={cn('glass anim-rise relative w-full overflow-hidden rounded-2xl shadow-2xl', className)}
        style={{ maxWidth: width, maxHeight: '90vh' }}
      >
        {!hideClose ? (
          <button
            type="button"
            onClick={onClose}
            className="icon-btn absolute end-3 top-3 z-20"
            aria-label={fa ? 'بستن' : 'Close'}
          >
            <X size={16} />
          </button>
        ) : null}
        {children}
      </div>
    </dialog>,
    document.body
  )
}
