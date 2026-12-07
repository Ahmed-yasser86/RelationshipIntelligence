# Relationship Intelligence Client

React 19 + Vite + TypeScript + Tailwind CSS v4 + shadcn/ui frontend for the
Relationship Intelligence backend (`RelationshipIntelligence.Api`). Screen
tour and the AI's role on each screen: `docs/user-experience.md`.

## Run

```bash
npm install
cp .env.example .env   # set VITE_API_URL to the API origin (default http://localhost:5156)
npm run dev
```

## Check

```bash
npm run lint
npx tsc --noEmit -p tsconfig.app.json
npm run build
```

## End-to-end

Playwright specs live in `tests/e2e` and need a running API with seeded data.
Set `E2E_EMAIL` and `E2E_PASSWORD` (optionally `E2E_API_URL`, `E2E_WEB_URL`),
then:

```bash
npx playwright test
```
