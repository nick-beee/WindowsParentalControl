import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App'
import { readPageHost, readPageView, readServerUrl, readVersion } from './pageInfo'
import { applyTheme, storedTheme } from './theme'
import './styles.css'

// The theme of the parent before the first render, so the page does not flash in the other theme.
applyTheme(storedTheme())

const root = document.getElementById('root')
if (root) {
  createRoot(root).render(
    <StrictMode>
      <App view={readPageView()} version={readVersion()} host={readPageHost()} serverUrl={readServerUrl()} />
    </StrictMode>,
  )
}
