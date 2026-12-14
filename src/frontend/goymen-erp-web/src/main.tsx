import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { installAntiforgeryFetch } from './shell/antiforgery.ts'
import { applyGlassPreference, readGlassPreference } from './shell/glassPreference.ts'

// KIM-D31: one shared mechanism adds the antiforgery header to every cookie-session write.
installAntiforgeryFetch((import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1')

// A-PG4: the viewer's saved glass choice (on by default since #1189 7699096055 md.4; off only if they turned it off)
// applies before the first paint.
applyGlassPreference(readGlassPreference())

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
