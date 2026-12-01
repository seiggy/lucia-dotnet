import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Loader2, Save } from 'lucide-react'
import Field from '../Field'
import ToggleSwitch from '../ToggleSwitch'
import Notice from '../family/Notice'
import CopyValue from './CopyValue'
import { getOidcSettings, saveOidcSettings } from '../../family-api'
import type { OidcSettings, OidcSettingsUpdate } from '../../family-api'
import { errorText, input, primaryButton, secondaryButton, section, sectionHint, sectionTitle } from '../family/familyStyles'

interface Draft {
  enabled: boolean
  portalEnabled: boolean
  authority: string
  metadataAddress: string
  requireHttpsMetadata: boolean
  portalClientId: string
  appClientId: string
  audience: string
  appScopes: string
}

type SecretMode = 'keep' | 'replace' | 'remove'

const REQUIRED = 'Required while this sign-in is on.'

function toDraft(settings: OidcSettings): Draft {
  return {
    enabled: settings.enabled,
    portalEnabled: settings.portalEnabled,
    authority: settings.authority ?? '',
    metadataAddress: settings.metadataAddress ?? '',
    requireHttpsMetadata: settings.requireHttpsMetadata,
    portalClientId: settings.portalClientId ?? '',
    appClientId: settings.appClientId ?? '',
    audience: settings.audience ?? '',
    appScopes: settings.appScopes ?? '',
  }
}

function discoveryPlaceholder(authority: string) {
  const base = authority.trim().replace(/\/+$/, '')
  return `${base || 'https://login.example.com'}/.well-known/openid-configuration`
}

/**
 * Single sign-on with an OpenID Connect provider, for administrators on this portal and for
 * family members in the Lucia apps. Changes apply after Lucia restarts.
 */
export default function SingleSignOnPanel() {
  const queryClient = useQueryClient()
  const settingsQuery = useQuery({ queryKey: ['oidc-settings'], queryFn: ({ signal }) => getOidcSettings(signal) })
  const settings = settingsQuery.data
  const [draft, setDraft] = useState<Draft | null>(null)
  const [secret, setSecret] = useState('')
  const [secretMode, setSecretMode] = useState<SecretMode>('keep')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<{ error: boolean; text: string } | null>(null)

  useEffect(() => {
    if (settings) {
      setDraft(toDraft(settings))
    }
  }, [settings])

  if (settingsQuery.isLoading || (settings && !draft)) {
    return <div role="status" aria-label="Loading single sign-on settings" className="h-96 animate-pulse rounded-xl bg-basalt/70" />
  }
  if (settingsQuery.isError || !settings || !draft) {
    return (
      <div role="alert" className="rounded-xl border border-rose/30 bg-rose/8 p-4 text-sm text-rose">
        <p>{settingsQuery.error?.message ?? 'Could not load single sign-on settings.'}</p>
        <button type="button" className={`mt-3 ${secondaryButton}`} onClick={() => void settingsQuery.refetch()}>Try again</button>
      </div>
    )
  }

  function update(changes: Partial<Draft>) {
    setDraft(current => (current ? { ...current, ...changes } : current))
    setNotice(null)
  }

  const needsProvider = draft.enabled || draft.portalEnabled
  const errors = {
    authority: needsProvider && !draft.authority.trim() ? 'Required while portal or app sign-in is on.' : undefined,
    portalClientId: draft.portalEnabled && !draft.portalClientId.trim() ? REQUIRED : undefined,
    appClientId: draft.enabled && !draft.appClientId.trim() ? REQUIRED : undefined,
    audience: draft.enabled && !draft.audience.trim() ? REQUIRED : undefined,
  }
  const invalid = Object.values(errors).some(Boolean)
  const hasSecret = settings.hasPortalClientSecret

  async function save() {
    if (!draft) {
      return
    }
    setBusy(true)
    setNotice(null)
    const body: OidcSettingsUpdate = {
      enabled: draft.enabled,
      portalEnabled: draft.portalEnabled,
      authority: draft.authority.trim() || undefined,
      metadataAddress: draft.metadataAddress.trim() || undefined,
      requireHttpsMetadata: draft.requireHttpsMetadata,
      portalClientId: draft.portalClientId.trim() || undefined,
      appClientId: draft.appClientId.trim() || undefined,
      audience: draft.audience.trim() || undefined,
      appScopes: draft.appScopes.trim() || undefined,
      portalClientSecret: secretMode !== 'remove' && secret.trim() ? secret.trim() : undefined,
      clearPortalClientSecret: secretMode === 'remove',
    }
    try {
      const saved = await saveOidcSettings(body)
      queryClient.setQueryData(['oidc-settings'], saved)
      setSecret('')
      setSecretMode('keep')
      setNotice({ error: false, text: saved.restartRequired ? 'Saved. Restart Lucia to apply these settings.' : 'Saved.' })
    } catch (error) {
      setNotice({ error: true, text: errorText(error, 'Could not save single sign-on settings.') })
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="space-y-6">
      <div>
        <h2 className="font-display text-lg font-semibold text-light">Single sign-on</h2>
        <p className={sectionHint}>
          Let people sign in with an OpenID Connect provider such as Microsoft Entra ID, Google, Authentik, or Keycloak.
          Lucia accepts an account only after you link it to a family member, and permissions always come from that member, never from the provider.
        </p>
        <dl className="mt-4 flex flex-wrap gap-x-6 gap-y-2 text-sm">
          <Status label="Portal sign-in" active={settings.portalActive} />
          <Status label="App sign-in" active={settings.active} />
        </dl>
        {settings.restartRequired && (
          <p className="mt-2 text-sm text-amber">Saved changes apply after Lucia restarts.</p>
        )}
      </div>

      <div className="space-y-6 rounded-xl border border-stone bg-charcoal p-4 sm:p-6">
        <section aria-labelledby="sso-provider" className={section}>
          <div>
            <h3 id="sso-provider" className={sectionTitle}>Identity provider</h3>
            <p className={sectionHint}>Shared by portal and app sign-in.</p>
          </div>
          <Field label="Authority" hint="The provider's issuer URL." error={errors.authority}>
            {control => (
              <input {...control} className={input} type="url" inputMode="url" spellCheck={false} disabled={busy}
                value={draft.authority} placeholder="https://login.microsoftonline.com/<tenant>/v2.0"
                onChange={event => update({ authority: event.target.value })} />
            )}
          </Field>
          <Field label="Discovery document" optional
            hint="The OAuth 2.0 / OpenID configuration endpoint. Leave empty when the provider serves it at the address shown.">
            {control => (
              <input {...control} className={input} type="url" inputMode="url" spellCheck={false} disabled={busy}
                value={draft.metadataAddress} placeholder={discoveryPlaceholder(draft.authority)}
                onChange={event => update({ metadataAddress: event.target.value })} />
            )}
          </Field>
          <ToggleRow title="Require HTTPS for the provider" hint="Turn off only for a provider on your local network without TLS.">
            <ToggleSwitch label="Require HTTPS for the provider" checked={draft.requireHttpsMetadata} disabled={busy}
              onChange={requireHttpsMetadata => update({ requireHttpsMetadata })} />
          </ToggleRow>
        </section>

        <section aria-labelledby="sso-portal" className={section}>
          <ToggleRow id="sso-portal" heading title="Portal sign-in"
            hint="Adds a sign-in button to this portal's login page. Only accounts linked to an Administrator family member get in; everyone else keeps using an API key.">
            <ToggleSwitch label="Portal sign-in" checked={draft.portalEnabled} disabled={busy}
              onChange={portalEnabled => update({ portalEnabled })} />
          </ToggleRow>
          <div>
            <p className="mb-1.5 text-xs font-medium text-fog">Redirect URI to register</p>
            <ul className="space-y-2">
              {settings.portalRedirectUris.map(uri => <CopyValue key={uri} value={uri} name={`redirect URI ${uri}`} />)}
            </ul>
            <p className="mt-1.5 text-xs text-dust">
              Register Lucia as a web application and add {settings.portalRedirectUris.length > 1 ? 'each address you open Lucia from' : 'this address'}.
              {settings.portalRedirectUris.length === 1 && ' Set Auth:PublicBaseUrl if you also reach Lucia at another address.'}
            </p>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Client ID" error={errors.portalClientId}>
              {control => (
                <input {...control} className={`${input} font-mono`} spellCheck={false} autoComplete="off" disabled={busy}
                  value={draft.portalClientId} onChange={event => update({ portalClientId: event.target.value })} />
              )}
            </Field>
            {hasSecret && secretMode === 'keep' ? (
              <div>
                <p className="mb-1.5 text-xs font-medium text-fog">Client secret</p>
                <div className="flex min-h-11 flex-wrap items-center gap-2">
                  <span className="text-sm text-cloud">Saved</span>
                  <button type="button" className={secondaryButton} disabled={busy} onClick={() => { setSecretMode('replace'); setNotice(null) }}>Replace</button>
                  <button type="button" className={secondaryButton} disabled={busy} onClick={() => { setSecretMode('remove'); setNotice(null) }}>Remove</button>
                </div>
              </div>
            ) : secretMode === 'remove' ? (
              <div>
                <p className="mb-1.5 text-xs font-medium text-fog">Client secret</p>
                <div className="flex min-h-11 flex-wrap items-center gap-2">
                  <span className="text-sm text-amber">Removed when you save</span>
                  <button type="button" className={secondaryButton} disabled={busy} onClick={() => setSecretMode('keep')}>Undo</button>
                </div>
              </div>
            ) : (
              <Field label="Client secret" optional
                hint={hasSecret ? 'Replaces the saved secret when you save.' : 'Required by Microsoft Entra ID and Google. Leave empty for a public client that uses PKCE.'}>
                {control => (
                  <div className="flex gap-2">
                    <input {...control} className={`${input} font-mono`} type="password" autoComplete="new-password" spellCheck={false} disabled={busy}
                      value={secret} onChange={event => { setSecret(event.target.value); setNotice(null) }} />
                    {hasSecret && (
                      <button type="button" className={secondaryButton} disabled={busy} onClick={() => { setSecret(''); setSecretMode('keep') }}>Cancel</button>
                    )}
                  </div>
                )}
              </Field>
            )}
          </div>
          <p className="text-xs leading-5 text-dust">
            Lucia requests the <code className="font-mono text-cloud">openid</code> and <code className="font-mono text-cloud">profile</code> scopes.
            Link each administrator's account under{' '}
            <Link to="/family" className="text-amber underline-offset-2 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber/60">Family</Link>
            {' '}→ member → Devices &amp; sign-in.
          </p>
        </section>

        <section aria-labelledby="sso-apps" className={section}>
          <ToggleRow id="sso-apps" heading title="App sign-in"
            hint="Lets family members sign in to the Lucia apps with the provider. Pairing with a QR code works either way.">
            <ToggleSwitch label="App sign-in" checked={draft.enabled} disabled={busy}
              onChange={enabled => update({ enabled })} />
          </ToggleRow>
          <div>
            <div className="mb-1.5 flex items-center gap-2">
              <p className="text-xs font-medium text-fog">Redirect URIs to register</p>
              <span className="rounded-md border border-stone px-1.5 py-0.5 text-[0.625rem] font-medium text-dust">Planned</span>
            </div>
            <ul className="space-y-2">
              {settings.appRedirectUris.map(app => <CopyValue key={app.uri} label={app.platform} value={app.uri} />)}
            </ul>
            <p className="mt-1.5 text-xs text-dust">
              The apps haven't shipped yet, so these addresses may change. Register one public client with no secret, for all platforms.
            </p>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="App client ID" error={errors.appClientId} hint="The public client the apps sign in with.">
              {control => (
                <input {...control} className={`${input} font-mono`} spellCheck={false} autoComplete="off" disabled={busy}
                  value={draft.appClientId} onChange={event => update({ appClientId: event.target.value })} />
              )}
            </Field>
            <Field label="Audience" error={errors.audience} hint="The aud claim of tokens sent to Lucia, usually the API's client ID or URI.">
              {control => (
                <input {...control} className={`${input} font-mono`} spellCheck={false} autoComplete="off" disabled={busy}
                  value={draft.audience} placeholder="api://lucia" onChange={event => update({ audience: event.target.value })} />
              )}
            </Field>
          </div>
          <Field label="Scopes" optional
            hint="Space-separated. Include the API scope that issues tokens for the audience, for example api://lucia/access.">
            {control => (
              <input {...control} className={`${input} font-mono`} spellCheck={false} autoComplete="off" disabled={busy}
                value={draft.appScopes} placeholder={settings.defaultAppScopes} onChange={event => update({ appScopes: event.target.value })} />
            )}
          </Field>
          <p className="text-xs leading-5 text-dust">
            The apps read these settings from <code className="font-mono text-cloud">/api/auth/oidc/app</code> before they sign in.
          </p>
        </section>
      </div>

      <Notice notice={notice} />

      <div className="flex justify-end">
        <button type="button" className={primaryButton} disabled={busy || invalid} onClick={() => void save()}>
          {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> : <Save className="h-4 w-4" aria-hidden="true" />}
          Save single sign-on
        </button>
      </div>
    </div>
  )
}

/** Active or off status for one kind of sign-in. */
function Status({ label, active }: { label: string; active: boolean }) {
  return (
    <div className="flex items-center gap-2">
      <dt className="text-fog">{label}</dt>
      <dd className={`flex items-center gap-1.5 font-medium ${active ? 'text-sage' : 'text-dust'}`}>
        <span className={`h-1.5 w-1.5 rounded-full ${active ? 'bg-sage' : 'bg-ash'}`} aria-hidden="true" />
        {active ? 'Active' : 'Off'}
      </dd>
    </div>
  )
}

interface ToggleRowProps {
  id?: string
  /** Render the title as the section heading. */
  heading?: boolean
  title: string
  hint: string
  children: ReactNode
}

/** A title and hint with its switch aligned to the right. */
function ToggleRow({ id, heading, title, hint, children }: ToggleRowProps) {
  return (
    <div className="flex items-start justify-between gap-4">
      <div>
        {heading
          ? <h3 id={id} className={sectionTitle}>{title}</h3>
          : <p className="text-sm font-medium text-light">{title}</p>}
        <p className={heading ? sectionHint : 'text-xs leading-5 text-fog'}>{hint}</p>
      </div>
      <div className="shrink-0 pt-0.5">{children}</div>
    </div>
  )
}
