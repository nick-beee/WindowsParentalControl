import { createContext, useContext, useMemo, type ReactNode } from 'react'
import type { PageHost } from '../pageInfo'
import { api, type Api } from './client'

interface AdminApiContext {
  api: Api
  host: PageHost
}

// Without a provider the cards use the PC client: the page of the PC needs no provider.
const Context = createContext<AdminApiContext>({ api, host: 'pc' })

/**
 * Gives the cards the client of the selected host and device (central-policy-server design D16). On the Policy
 * Server, the page puts each device in its own provider with a new key. So a change of the device starts the cards
 * again, and no answer for the previous device reaches them.
 */
export function ApiProvider({ value, host, children }: { value: Api; host: PageHost; children: ReactNode }) {
  const context = useMemo(() => ({ api: value, host }), [value, host])
  return <Context.Provider value={context}>{children}</Context.Provider>
}

/** The admin client of the cards. */
export function useApi(): Api {
  return useContext(Context).api
}

/** The host of the cards: 'pc' or 'server'. */
export function useHost(): PageHost {
  return useContext(Context).host
}
