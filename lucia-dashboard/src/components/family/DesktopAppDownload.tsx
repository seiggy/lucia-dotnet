import { useQuery } from '@tanstack/react-query'
import { Download, Monitor } from 'lucide-react'
import { getMemberAppInfo } from '../../family-api'
import { secondaryButton } from './familyStyles'

/**
 * Offers the Windows companion app this server hosts. Installed apps update themselves from the
 * same server, so there's nothing else to set up.
 */
export default function DesktopAppDownload() {
  const info = useQuery({ queryKey: ['member-app'], queryFn: ({ signal }) => getMemberAppInfo(signal), staleTime: 60_000, retry: false })
  if (!info.data?.available) return null

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-stone bg-basalt/50 p-4">
      <div className="flex min-w-0 items-center gap-3">
        <Monitor className="h-5 w-5 shrink-0 text-amber" aria-hidden="true" />
        <div className="min-w-0">
          <p className="text-sm font-medium text-light">Lucia for Windows {info.data.version && <span className="font-normal text-dust">· {info.data.version}</span>}</p>
          <p className="text-xs leading-5 text-fog">Install it on the computer, then create a pairing code here and paste it into the app. It keeps itself up to date from this server.</p>
        </div>
      </div>
      <a href={info.data.installerUrl} className={secondaryButton} download>
        <Download className="h-4 w-4" aria-hidden="true" /> Download
      </a>
    </div>
  )
}
