# SmartSupport AI — Web app

React 19 + TypeScript, Vite, Tailwind CSS v4, shadcn-style components on Radix primitives, TanStack Query, React Hook Form + Zod, Recharts, Axios.

```bash
npm install
npm run dev        # http://localhost:5173 (proxies /api to http://localhost:5080)
npm run build      # type-check + production build to dist/
```

Change the API address with `VITE_API_PROXY_TARGET` in a `.env` file (see `.env.example`).

## Structure

```
src/
  components/ui/       Button, inputs, select, switch, dialog, dropdown menu, table, badge, panel
  components/common/   PageHeader, EmptyState, ErrorState, ConfirmDialog, Pagination, StatTile, skeletons
  layouts/             AuthLayout, AppLayout (sidebar, account menu, verify-email banner)
  pages/               one file per screen
  features/<area>/     API calls, query keys and Zod schemas per backend area
  services/http.ts     Axios client: in-memory access token, single-flight refresh, envelope unwrapping
  context/             AuthProvider (session restore, roles)
  routes/              router + guards (RequireAuth, GuestOnly)
  types/               API envelope and DTO types mirroring the backend
  utils/               formatting, error normalization, class merging
```

## Conventions

- Every request goes through `services/http.ts` and returns the unwrapped `data` of the API envelope; errors are normalized with `toApiError`, and server field errors are mapped onto forms with `applyFieldErrors`.
- Access tokens are kept in memory only. The refresh token is an httpOnly cookie the browser sends to `/api/auth/*`. The app restores the session on load by calling `/api/auth/refresh`.
- Route guards hide screens a role can't use, but the API is the authority: every permission is enforced server-side.
- Lists use server-side paging, filtering and sorting; screens show loading skeletons, empty states and retryable error states.
