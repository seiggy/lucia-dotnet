import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { Sparkles, ArrowRight, LogIn } from 'lucide-react'
import CopyValue from '../components/configuration/CopyValue'

interface SsoError {
  code: string
  issuer: string | null
  subject: string | null
}

const SSO_MESSAGES: Record<string, string> = {
  unlinked: "This account isn't linked to a Lucia administrator. Ask an administrator to link it under Family, on the member's Devices & sign-in tab, with these values:",
  'not-admin': "This account belongs to a family member who isn't an administrator. Family members sign in to the Lucia apps instead.",
  provider: "Your provider didn't finish signing you in. Try again, or use an API key.",
  unavailable: "Single sign-on isn't set up for this portal. Use an API key.",
}

export default function LoginPage() {
  const { login, portalSso } = useAuth()
  const [parameters, setParameters] = useSearchParams()
  const [apiKey, setApiKey] = useState('')
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)
  const [ssoError] = useState<SsoError | null>(() => {
    const code = parameters.get('sso_error')
    return code ? { code, issuer: parameters.get('iss'), subject: parameters.get('sub') } : null
  })

  useEffect(() => {
    if (parameters.has('sso_error')) {
      setParameters({}, { replace: true })
    }
  }, [parameters, setParameters])

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setError('')
    setLoading(true)

    try {
      await login(apiKey)
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Login failed')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="flex min-h-screen items-center justify-center bg-observatory px-4 pt-24 sm:pt-0">
      {/* Ambient glow */}
      <div className="pointer-events-none absolute inset-0 overflow-hidden">
        <div className="absolute left-1/2 top-1/3 h-[500px] w-[500px] -translate-x-1/2 -translate-y-1/2 rounded-full bg-amber/[0.03] blur-[100px]" />
      </div>

      <div className="relative w-full max-w-sm">
        {/* Logo */}
        <div className="mb-8 text-center">
          <div className="mx-auto mb-4 flex h-14 w-14 items-center justify-center rounded-2xl bg-amber/10 glow-amber">
            <Sparkles className="h-7 w-7 text-amber" />
          </div>
          <h1 className="font-display text-2xl font-semibold tracking-tight text-light">
            Lucia
          </h1>
          <p className="mt-1.5 text-sm text-fog">
            {portalSso ? 'Sign in to continue' : 'Enter your API key to continue'}
          </p>
        </div>

        {/* Card */}
        <div className="glass-panel rounded-2xl p-6 glow-amber-sm">
          {ssoError && (
            <div role="alert" className="mb-5 space-y-3 rounded-xl border border-ember/30 bg-ember/10 px-4 py-3 text-sm text-rose">
              <p>{SSO_MESSAGES[ssoError.code] ?? "Sign-in didn't finish. Try again, or use an API key."}</p>
              {ssoError.code === 'unlinked' && ssoError.issuer && ssoError.subject && (
                <ul className="space-y-2">
                  <CopyValue label="Issuer" value={ssoError.issuer} />
                  <CopyValue label="Subject" value={ssoError.subject} />
                </ul>
              )}
            </div>
          )}

          {portalSso && (
            <>
              <a
                href="/api/auth/oidc/login"
                className="group flex w-full items-center justify-center gap-2 rounded-xl bg-amber px-4 py-3 text-sm font-semibold text-on-accent transition-all hover:bg-amber-glow focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber/60"
              >
                <LogIn className="h-4 w-4" aria-hidden="true" />
                Sign in with single sign-on
              </a>
              <div className="my-5 flex items-center gap-3 text-xs text-dust" aria-hidden="true">
                <span className="h-px flex-1 bg-stone" />
                or use an API key
                <span className="h-px flex-1 bg-stone" />
              </div>
            </>
          )}

          <form onSubmit={handleSubmit} className="space-y-5">
            <div>
              <label htmlFor="apiKey" className="mb-1.5 block text-xs font-medium uppercase tracking-wider text-dust">
                API Key
              </label>
              <input
                id="apiKey"
                type="password"
                value={apiKey}
                onChange={(e) => setApiKey(e.target.value)}
                placeholder="lk_..."
                className="w-full rounded-xl border border-stone bg-basalt px-4 py-3 text-sm text-light placeholder-dust/60 input-focus transition-colors"
                autoFocus={!portalSso}
                required
              />
            </div>

            {error && (
              <div className="rounded-xl border border-ember/30 bg-ember/10 px-4 py-2.5 text-sm text-rose">
                {error}
              </div>
            )}

            <button
              type="submit"
              disabled={loading || !apiKey.trim()}
              className={`group flex w-full items-center justify-center gap-2 rounded-xl px-4 py-3 text-sm font-semibold transition-all disabled:cursor-not-allowed disabled:opacity-40 ${
                portalSso
                  ? 'border border-stone bg-basalt text-fog hover:border-amber/40 hover:text-light'
                  : 'bg-amber text-on-accent hover:bg-amber-glow'
              }`}
            >
              {loading ? (
                <span className="flex items-center gap-2">
                  <span className="h-4 w-4 animate-spin rounded-full border-2 border-void/30 border-t-void" />
                  Signing in...
                </span>
              ) : (
                <>
                  Sign In
                  <ArrowRight className="h-4 w-4 transition-transform group-hover:translate-x-0.5" />
                </>
              )}
            </button>
          </form>
        </div>
      </div>
    </div>
  )
}
