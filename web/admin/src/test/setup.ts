import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, vi } from 'vitest'

afterEach(() => {
  cleanup()
  // A test that replaces window.location (the logout) must not leave it for the next test.
  vi.unstubAllGlobals()
  // The route (hash) and the stored choices of one test must not reach the next test.
  window.history.replaceState(null, '', '/')
  try {
    window.localStorage.clear()
  } catch {
    // No storage in this environment.
  }
})
