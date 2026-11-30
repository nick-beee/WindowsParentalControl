import { AdminApp } from './views/AdminApp'
import { LoginView } from './views/LoginView'
import { ServerHomeView } from './views/ServerHomeView'
import { ServerSetupView } from './views/ServerSetupView'
import { SetupView } from './views/SetupView'
import type { PageHost, PageView } from './pageInfo'

export function App({ view, version, host = 'pc' }: { view: PageView; version: string; host?: PageHost }) {
  if (host === 'server') {
    // The Policy Server (central-policy-server): the setup with the Setup Token, the login, and the signed-in page.
    switch (view) {
      case 'setup':
        return <ServerSetupView />
      case 'app':
        return <ServerHomeView version={version} />
      default:
        return <LoginView />
    }
  }
  switch (view) {
    case 'setup':
      return <SetupView />
    case 'refused':
      return <LoginView refused />
    case 'app':
      return <AdminApp version={version} />
    default:
      return <LoginView />
  }
}
