import { AdminApp } from './views/AdminApp'
import { LoginView } from './views/LoginView'
import { ManagedView } from './views/ManagedView'
import { ServerApp } from './views/ServerApp'
import { ServerSetupView } from './views/ServerSetupView'
import { SetupView } from './views/SetupView'
import type { PageHost, PageView } from './pageInfo'

interface Props {
  view: PageView
  version: string
  host?: PageHost
  /** The address of the Policy Server for the view 'managed' (meta tag pc-server-url). */
  serverUrl?: string
}

export function App({ view, version, host = 'pc', serverUrl = '' }: Props) {
  if (host === 'server') {
    // The Policy Server (central-policy-server): the setup with the Setup Token, the login, and the signed-in page.
    switch (view) {
      case 'setup':
        return <ServerSetupView />
      case 'app':
        return <ServerApp version={version} />
      default:
        return <LoginView />
    }
  }
  switch (view) {
    case 'setup':
      return <SetupView />
    case 'refused':
      return <LoginView refused />
    case 'managed':
      return <ManagedView serverUrl={serverUrl} />
    case 'app':
      return <AdminApp version={version} />
    default:
      return <LoginView />
  }
}
