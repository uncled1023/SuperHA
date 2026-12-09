# Changelog

## 0.4.0

- **Pages.** A view taller than the screen is split into pages instead of being cut off. Cards are never split, and section headings stay with their cards. On the tablet, swipe or tap the `‹ 1 / 3 ›` bar; the preview panel and dashboard toggle have page buttons too.
- **Darker greys** for tracks, dividers and secondary text. The Supernote shows light greys much paler than a monitor, so the thermostat and gauge tracks used to vanish. The preview's "16 greys" mode now mimics the panel, so you'll see that in HA too.
- **Calendar agenda.** HA's `calendar` card and the Atomic Calendar Revive, Calendar Card Pro and Week Planner custom cards now show the next few days of events, grouped by day. Events under way say "Now", locations appear on a second line, and with several calendars each gets its own mark (dot, ring, square). Events come from `calendar.get_events` and are re-read every 10 minutes, and whenever a calendar starts or ends an event.
- **Icons.** Tiles, buttons, entity rows, glance cards, headings and entity cards show Home Assistant's own icons (Material Design Icons): your `icon:` settings, an entity's custom icon, or HA's default for its type, device class and state, such as an open or closed door or a battery level.
- **Graphs.** `sensor` cards with `graph: line` get a line graph, `history-graph` draws numeric entities as charts (grouped by unit, lines told apart by dashes instead of colour) and anything else as on/off timelines, and `custom:mini-graph-card` shows its value over a graph of all its entities. History comes from HA's recorder.
- **Weather.** `weather-forecast` shows the weather now (icon, temperature, condition, humidity, wind) and a daily, hourly or twice-daily forecast, from `weather.get_forecasts`.
- Fixed: clicking a tile in the add-on panel did nothing (since 0.3.0).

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
