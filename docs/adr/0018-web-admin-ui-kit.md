# 18. A UI Kit for the Web Admin: Tailwind CSS, Own Components, One Page With a Sidebar

## Status
Accepted (2026-12-08). The parent asked for a better look of the server web admin ("use some admin templates maybe"). The orchestrator decided the details under the delegation of the user. This is a change of the look only: no route, API call, test or behaviour changes. No spec names the layout of the web admin, so the change has no OpenSpec delta.

## Context
The web admin (ADR 0009) is one React app for two hosts: the local PC and the Policy Server. Before this ADR it had one hand-written CSS file with a dark theme only, emoji as icons, and all cards one below the other without navigation. On a phone, the wide tables scrolled to the side, and the parent uses an iPhone.

Both hosts send a strict CSP (`AdminPageContract.ContentSecurityPolicy`): `style-src 'self'` and `script-src 'self'`. So the page cannot use an inline `<style>` element, an inline script, or a file from a CDN. React `style={...}` props are permitted, because React writes them through the CSSOM and not as an HTML attribute. The service embeds `web/admin/dist`, so the size of the bundle goes into each installer and each server image.

## Decision
1. **Tailwind CSS 4 at build time.** The Vite plugin `@tailwindcss/vite` makes one CSS file from `src/styles.css`. Nothing makes CSS at run time. The colors are tokens (CSS variables) for a light and a dark theme.
2. **Own components in the style of shadcn/ui, not a component library.** The cards keep their class names (`card`, `btn`, `badge`, `banner`, `input`, the tables). `styles.css` gives these classes the new look with `@apply`, so both hosts and each card change in one file. The new frame is `components/AppShell.tsx`.
3. **No Radix primitives and no toast library.** The modal parts of Radix (Dialog, Select, the modal menus) lock the scroll through `react-remove-scroll`, which adds a `<style>` element at run time. The CSP blocks it. Toast libraries such as sonner also add a `<style>` element. The app keeps its own `Modal` (role `dialog`, Escape, a click on the backdrop) and its own `NoticeProvider`, now as toasts.
4. **lucide-react for the icons.** The bundle contains only the icons that the app imports. The icons replace the emoji of the headings and the buttons. The child request page keeps its own CSS and its emoji: it is a page for the child, not part of the admin.
5. **One page with a sidebar.** Each card stays mounted on one page. A link in the sidebar scrolls to its part of the page (`PageSection`). On a narrow screen the sidebar is a drawer behind a menu button. So each card loads and refreshes as before, and the tests that find cards on one page stay valid.
6. **The theme follows the system.** Without a choice, a CSS media query selects the theme. A choice of the parent goes to `localStorage` of the browser and sets `data-theme` on `<html>`. `main.tsx` sets it before the first render, because the CSP forbids an inline script in `index.html`.
7. **Tables become blocks on a phone.** A table with the class `table-stack` shows each row as a block below 640 px. Each cell shows its column name from `data-label` (CSS `content: attr(data-label)`).

### Rejected alternatives
- **A finished admin template** (for example a Bootstrap or Tailwind dashboard template): it brings its own JavaScript, often a CDN, and markup that does not fit the existing cards.
- **A CSS-in-JS library** (styled-components, Emotion): it adds `<style>` elements at run time. The CSP blocks them, and a nonce would need a change of both hosts.
- **Radix primitives with a nonce**: both hosts would need a nonce for each response. That changes the CSP and the hosts for a small gain.
- **One route for each part of the page**: a card would load again at each change of the route, and the polls of the cards would stop while their part is not shown. That is a change of behaviour. It is a possible next step.

## Consequences
- Each build of the service still needs Node.js. `tailwindcss` and `@tailwindcss/vite` are dev dependencies; `lucide-react` is a run-time dependency.
- The admin bundle grows: the CSS from 11 kB to about 49 kB (gzip 3 kB to 8 kB), and the JavaScript of the admin from 119 kB to about 142 kB (gzip 30 kB to 37 kB). The shared React file does not change.
- A new card uses the existing classes and a lucide icon in its `h2`. A new wide table gets `table-stack` and `data-label` on its cells.
- A new part of the page gets a `PageSection` and a link in the `nav` list of `ServerApp` or `AdminApp`.
