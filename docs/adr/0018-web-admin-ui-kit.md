# 18. A UI Kit for the Web Admin: Tailwind CSS, Own Components, One Page for Each Item of a Sidebar

## Status
Accepted (2026-12-08). The parent asked for a better look of the server web admin ("use some admin templates maybe"). The orchestrator decided the details under the delegation of the user. No spec names the layout of the web admin, so the change has no OpenSpec delta. No API call or server route changes.

Revised (2026-12-08). The parent reviewed the first version (one long page, the sidebar only scrolled) and rejected it: "it's single long page; it's wrong". Decision 5 now gives each item of the sidebar its own page on a hash route. The earlier text of decision 5 is in the rejected alternatives.

Revised again (2026-12-08). The parent asked to remove the many save buttons ("can you get rid of 100500 save buttons?"). Decision 8 gives each page one draft and one save bar.

## Context
The web admin (ADR 0009) is one React app for two hosts: the local PC and the Policy Server. Before this ADR it had one hand-written CSS file with a dark theme only, emoji as icons, and all cards one below the other without navigation. On a phone, the wide tables scrolled to the side, and the parent uses an iPhone.

Both hosts send a strict CSP (`AdminPageContract.ContentSecurityPolicy`): `style-src 'self'` and `script-src 'self'`. So the page cannot use an inline `<style>` element, an inline script, or a file from a CDN. React `style={...}` props are permitted, because React writes them through the CSSOM and not as an HTML attribute. The service embeds `web/admin/dist`, so the size of the bundle goes into each installer and each server image.

## Decision
1. **Tailwind CSS 4 at build time.** The Vite plugin `@tailwindcss/vite` makes one CSS file from `src/styles.css`. Nothing makes CSS at run time. The colors are tokens (CSS variables) for a light and a dark theme.
2. **Own components in the style of shadcn/ui, not a component library.** The cards keep their class names (`card`, `btn`, `badge`, `banner`, `input`, the tables). `styles.css` gives these classes the new look with `@apply`, so both hosts and each card change in one file. The new frame is `components/AppShell.tsx`.
3. **No Radix primitives and no toast library.** The modal parts of Radix (Dialog, Select, the modal menus) lock the scroll through `react-remove-scroll`, which adds a `<style>` element at run time. The CSP blocks it. Toast libraries such as sonner also add a `<style>` element. The app keeps its own `Modal` (role `dialog`, Escape, a click on the backdrop) and its own `NoticeProvider`, now as toasts.
4. **lucide-react for the icons.** The bundle contains only the icons that the app imports. The icons replace the emoji of the headings and the buttons. The child request page keeps its own CSS and its emoji: it is a page for the child, not part of the admin.
5. **One page for each item of the sidebar, on a hash route.** The address of a page is `/admin#/<route>`, for example `/admin#/zeiten`. `src/router.ts` reads the hash (`useSyncExternalStore` on `hashchange`); no router library. Both hosts serve only `/admin`, and the browser does not send the hash, so neither host needs a new route and the CSP does not change. The back and forward buttons, a reload and a deep link keep the page. An empty or unknown hash shows "Übersicht" and writes `#/uebersicht` with `history.replaceState`.
   - The server has Übersicht, Zeiten & Pausen, Kategorien & Apps, Nutzung, PCs, Telegram, Einstellungen. The PC has Übersicht, Zeiten & Pausen, Bildschirm, Kategorien & Apps, Nutzung, Einstellungen, Update. Einstellungen and Update are pages now, not dialogs.
   - Only the page of the route mounts. Each page loads its own data and owns its interval (`views/usePageData.ts`), so the polls of a page stop when the parent leaves it. The watch mode of the screen captures ends when the parent leaves "Bildschirm".
   - One poll stays in the frame of the server: the device list (every 30 seconds). The sidebar, the device picker and the overview need it.
   - The filter of "Nutzung" and the selected PC of the server stay in the state of the app, so they stay when the parent opens another page. The selected PC also goes to `localStorage` (a convenience only).
   - "Übersicht" is a dashboard: one tile for each child with the minutes of today, the state, the next Break and the quick actions (Sperren, +15/+30 Min., Pause beenden). On the PC the tiles use the live sessions, the dashboard and the Break state. The Policy Server has no live session: its tiles use the usage day that the PC sends every 5 minutes and the schedule of today, show no live state, and send Server Commands. The page says so.
   - The pages of one PC on the server start with a head with the name, the last contact and the device picker.
   - On a narrow screen the drawer closes after each change of the page, also after the back button.
6. **The theme follows the system.** Without a choice, a CSS media query selects the theme. A choice of the parent goes to `localStorage` of the browser and sets `data-theme` on `<html>`. `main.tsx` sets it before the first render, because the CSP forbids an inline script in `index.html`.
7. **Tables become blocks on a phone.** A table with the class `table-stack` shows each row as a block below 640 px. Each cell shows its column name from `data-label` (CSS `content: attr(data-label)`).

8. **One draft and one save bar for each page.** A page with fields (Zeiten & Pausen, Kategorien & Apps, Einstellungen) has one `SaveScope` (`src/save/`). No row and no card has its own save button.
   - The fields write to the draft of the page. The draft holds only the fields that differ from the data of the host (`save/draft.ts`), so the reload of a page every 10 seconds does not overwrite an edit.
   - While the draft differs from the data of the host, a bar stays at the bottom of the window: the number and the names of the changed parts, "Verwerfen" and "Speichern". Ctrl+S or Cmd+S also saves. A changed row and a changed field have a mark.
   - "Speichern" runs the save plan (`save/plan.ts`): one request for each changed part, on the existing routes, one after the other. A part is one Break Rule, one Category Break Rule, one Category Limit, one App Rule, or the settings. If one part is invalid, the page sends nothing. If the host refuses a part, the other parts still save; the refused part stays in the draft, and the bar names it with the text of the host.
   - The block switch of an App Rule is a field of the draft now. Before, it saved at once. No setting that changes the enforcement saves without "Speichern".
   - An action stays a button that acts at once: lock, bonus minutes, end a Break, approve or decline a Grace Request, delete a rule, add a rule, add or remove a PC, the Telegram token and the Telegram binding, the category of an app in "Nutzung". An action is a command with its own result, not an edit of a form. A dialog (the schedule, the lock, the message) keeps its one primary button.
   - The page asks before the parent loses a draft (`save/guard.ts`): a change of the route (also the back button), another PC in the device picker, the logout, and a close or a reload of the tab (`beforeunload`).
   - The API does not change.

### Rejected alternatives
- **Save each field at once (autosave)**: a wrong number in a limit would apply to the child before the parent sees it, and the parent could not check several changes together.
- **One save button for each card**: fewer buttons than one for each row, but "Zeiten & Pausen" would still have three, and the parent must still know which button belongs to which edit.
- **One new route that saves a page in one request**: it would make the save atomic, but both hosts would need the route and its tests. The parts are independent, so a report for each part is enough.
- **A finished admin template** (for example a Bootstrap or Tailwind dashboard template): it brings its own JavaScript, often a CDN, and markup that does not fit the existing cards.
- **A CSS-in-JS library** (styled-components, Emotion): it adds `<style>` elements at run time. The CSP blocks them, and a nonce would need a change of both hosts.
- **Radix primitives with a nonce**: both hosts would need a nonce for each response. That changes the CSP and the hosts for a small gain.
- **One long page, and a link of the sidebar scrolls to its part** (the first version of this ADR): the parent rejected it. The page was long on a phone, and each card loaded and polled also when it was not shown.
- **A router library** (React Router, TanStack Router, wouter): a hash router of 50 lines does the work. A library brings more code into each installer for no gain.
- **Routes with a path** (`/admin/zeiten`): both hosts would need a fallback route for each path. The hash needs no change of the hosts.

## Consequences
- Each build of the service still needs Node.js. `tailwindcss` and `@tailwindcss/vite` are dev dependencies; `lucide-react` is a run-time dependency.
- The admin bundle grows: the CSS from 11 kB to about 49 kB (gzip 3 kB to 8 kB), and the JavaScript of the admin from 119 kB to about 142 kB (gzip 30 kB to 37 kB). The shared React file does not change.
- A new card uses the existing classes and a lucide icon in its `h2`. A new wide table gets `table-stack` and `data-label` on its cells.
- A new page gets a route in `PC_ROUTES` or `SERVER_ROUTES`, a link in the `nav` list of `AdminApp` or `ServerApp`, and a case in the switch of the app. Its data goes in the page, not in the app, so the page alone polls.
- A new field of a page writes to the draft (`useDraft`), and its card gives the save bar a part (`useSaveSection`). A new action stays a button.
- A card loads again when the parent opens its page again. A Grace Request or a lock shows in the overview within 10 seconds, as before; the other pages show the state at their opening.
