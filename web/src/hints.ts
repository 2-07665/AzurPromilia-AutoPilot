// A single non-interactive hint covers the shell, dialogs and dynamically mounted controls.
export function installHints() {
  const tip = document.createElement('div')
  tip.className = tip.id = 'workbench-tip'
  tip.setAttribute('role', 'tooltip')
  tip.popover = 'manual'
  tip.hidden = true
  document.body.append(tip)

  let anchor: HTMLElement | undefined
  let label = ''
  let timer: number | undefined

  function dismiss() {
    if (!anchor) return
    window.clearTimeout(timer)
    tip.hidePopover?.()
    tip.hidden = true
    if (anchor.getAttribute('aria-describedby') === tip.id) anchor.removeAttribute('aria-describedby')
  }
  function release() {
    dismiss()
    if (anchor?.getAttribute('title') === '') anchor.title = label
    anchor = undefined
  }

  function show() {
    if (!anchor?.isConnected || anchor.title || !anchor.getClientRects().length) return release()
    const box = anchor.getBoundingClientRect()
    if (anchor.getAttribute('aria-label') !== label && !anchor.hasAttribute('aria-describedby'))
      anchor.setAttribute('aria-describedby', tip.id)
    tip.textContent = label
    tip.hidden = false
    tip.showPopover?.()
    const { offsetWidth: w, offsetHeight: h } = tip
    const x = box.left + (box.width - w) / 2
    const y = box.bottom + h + 18 <= innerHeight ? box.bottom + 8 : box.top - h - 8
    tip.style.left = Math.max(10, Math.min(x, innerWidth - w - 10)) + 'px'
    tip.style.top = Math.max(10, Math.min(y, innerHeight - h - 10)) + 'px'
  }

  function enter(event: Event) {
    const target = event.target
    if (!(target instanceof Element)) return
    if (event instanceof PointerEvent && (event.buttons || event.pointerType === 'touch')) return
    if (event.type === 'focusin' && !target.matches(':focus-visible')) return
    const next = target.closest('[title]')
    if (anchor === next) return
    release()
    if (!(next instanceof HTMLElement) || !next.title.trim() || next.matches('option, optgroup')) return
    anchor = next
    label = next.title
    // Suppress the native tooltip only while this control owns the hint.
    next.title = ''
    timer = window.setTimeout(show, event.type === 'focusin' ? 150 : 350)
  }
  function leave(event: MouseEvent | FocusEvent) {
    if (anchor && event.target instanceof Node && anchor.contains(event.target) &&
        !(event.relatedTarget instanceof Node && anchor.contains(event.relatedTarget))) release()
  }

  document.addEventListener('pointerover', enter, true)
  document.addEventListener('pointerout', leave, true)
  document.addEventListener('focusin', enter, true)
  document.addEventListener('focusout', leave, true)
  document.addEventListener('pointerdown', dismiss, true)
  document.addEventListener('click', event => {
    if (!(event.target instanceof Element) || !event.target.closest('[data-hint]')) return
    enter(event)
    window.clearTimeout(timer)
    show()
  }, true)
  document.addEventListener('keydown', dismiss, true)
  window.addEventListener('scroll', dismiss, true)
  window.addEventListener('resize', release)
  window.addEventListener('blur', release)
}
