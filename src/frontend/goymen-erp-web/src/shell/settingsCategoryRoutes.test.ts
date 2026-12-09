// Menü dilimi 6d/6e: a hub page's static route never shadows a screen route of the app.
import { describe, expect, it } from 'vitest'
import { CAPABILITY_ROUTE } from './capabilities'
import { NAV_HUBS } from './navigation'

describe('hub page routes', () => {
  it('are distinct and collide with no capability route', () => {
    const hubPaths = NAV_HUBS.map((hub) => hub.path)
    expect(new Set(hubPaths).size).toBe(hubPaths.length)
    const screens = new Set(Object.values(CAPABILITY_ROUTE))
    for (const path of hubPaths) expect(screens.has(path), path).toBe(false)
  })
})
