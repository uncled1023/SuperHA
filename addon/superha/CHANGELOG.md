# Changelog

## 0.3.0

- **E-ink toggle on your dashboards.** Use "Add e-ink toggle to dashboards" in the SuperHA panel, then reload a dashboard. A tablet button appears in the dashboard header and cycles through normal, side by side (your dashboard next to the Nomad or Manta, updating as you save edits) and e-ink only. Admin users only.
- The preview follows view paths as well as numbers, like HA's own URLs.
- Thermostat ranges such as `68–72°` shrink to fit instead of being cut off.
- Icon and logo versions for HA's dark theme.

## 0.2.0

- First release: live e-ink preview of any dashboard in the HA sidebar, for the Supernote Nomad and Manta, portrait or landscape.
- Native e-ink cards: entities, glance, tile, button, heading, markdown, entity/sensor, gauge, thermostat, vertical/horizontal stack, grid, conditional, and Mushroom entity-style cards. Anything else is listed as its entities.
- Sections, masonry and panel views.
- Redraws on state changes and dashboard edits; clicking a light or switch toggles it.
