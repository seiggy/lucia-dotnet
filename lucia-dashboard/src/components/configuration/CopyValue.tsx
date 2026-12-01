import { useEffect, useState } from 'react'
import { Check, Copy } from 'lucide-react'
import { copyTextToClipboard } from '../../utils/copy-text'

interface CopyValueProps {
  /** What the value is for, e.g. a platform name. */
  label?: string
  /** Accessible name of the value when there is no visible label. */
  name?: string
  value: string
}

/** A read-only value the user pastes elsewhere, such as a redirect URI, with a copy button. */
export default function CopyValue({ label, name, value }: CopyValueProps) {
  const [copied, setCopied] = useState(false)
  const [failed, setFailed] = useState(false)
  const subject = label ?? name ?? 'value'

  useEffect(() => {
    if (!copied) {
      return
    }
    const timer = window.setTimeout(() => setCopied(false), 2000)
    return () => window.clearTimeout(timer)
  }, [copied])

  async function copy() {
    try {
      await copyTextToClipboard(value)
      setFailed(false)
      setCopied(true)
    } catch {
      setFailed(true)
    }
  }

  return (
    <li className="flex items-center gap-3 rounded-xl border border-stone bg-basalt/60 py-1.5 pl-3 pr-1.5">
      <div className="min-w-0 flex-1">
        {label && <p className="text-xs text-dust">{label}</p>}
        <code className="block break-all font-mono text-xs leading-5 text-cloud">{value}</code>
      </div>
      <button type="button" onClick={() => void copy()}
        aria-label={copied ? `Copied ${subject}` : `Copy ${subject}`}
        className="inline-flex min-h-9 shrink-0 items-center gap-1.5 rounded-lg px-2.5 text-xs font-medium text-fog transition-colors hover:bg-stone/50 hover:text-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber/60">
        {copied ? <Check className="h-3.5 w-3.5 text-sage" aria-hidden="true" /> : <Copy className="h-3.5 w-3.5" aria-hidden="true" />}
        <span aria-live="polite">{copied ? 'Copied' : failed ? 'Select to copy' : 'Copy'}</span>
      </button>
    </li>
  )
}
