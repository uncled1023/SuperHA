# Changelog

## 0.6.1

- **History graph matches HA.** Thermostats (`climate`, `water_heater`) get their own chart of current temperature and targets, with heating shaded grey and cooling hatched, instead of an on/off strip. Their history is fetched with attributes. Lines are drawn as steps (a value holds until the next reading), as HA does, and charts follow the order the entities are listed.
- Sankey: rows grow to fit their band and the card sizes itself to match, so a large share (like "Untracked") no longer spills out of the card. Bands are drawn before labels, so no label is covered.

## 0.6.0

- **Energy cards**, from HA's energy dashboard settings and statistics (today, hour by hour, including the hour under way):
  - `energy-usage-graph`: hourly bars. Where energy came from sits above the line (grid solid, solar grey, battery hatched), and what went back sits below it (returned to the grid, stored in the battery), with today's totals in the legend.
  - `energy-sankey`: grid, solar and battery flowing into the home, then out to your biggest tracked devices, the rest of the devices, and "Untracked".
  - `energy-distribution`: grid, solar and battery around the home, with kWh and flow arrows.
  - `energy-date-selection`: today's date and total use so far.
- Both the older and newer energy settings layouts are read (grid `flow_from` / `flow_to`, or `stat_energy_from` / `stat_energy_to`).

## 0.5.2

- **Graphs stay current.** History is fetched every 5 minutes, but each state change is now added as it happens, so short windows (like a mini-graph with `hours_to_show: 0.1`) cover the whole window instead of going flat after the last fetch.
- mini-graph-card's `lower_bound` and `upper_bound` (fixed, or `~` for soft) set the graph's axis.

## 0.5.1

- **Tall vertical stacks page cleanly.** A `vertical-stack` taller than the screen is broken between its cards instead of being cut, in masonry and sections views; a stack that fits stays together. Stacks' `title` is now shown, and stays with the first card below it.
- Graphs accept short windows such as `hours_to_show: 0.1` (6 minutes) instead of forcing at least an hour.
- Icons for `data_rate` and `data_size` sensors.
- Camera cards say "Camera unavailable" or "Camera not found" instead of a generic message.
- `multiple-entity-row` shows "not found" and "—" for entities that no longer exist, instead of leaving blanks.

## 0.5.0

- **Controls.** Tiles show their `features`: `light-brightness` is a bar you tap at 10 %…100 %. Thermostats get − / + buttons for the target (two pairs for a low–high range) and their `climate-hvac-modes` feature as mode buttons. Every tap calls the matching HA service.
- **Tile `state_content`** (`state`, `last_changed`, or any attribute such as `hvac_action`), and lights that are on show their brightness.
- **Team Tracker** (`custom:teamtracker-card`): teams, kickoff time, venue and TV before the game; score, clock, count or down, and last play during; the result after.
- **Camera snapshots** for `custom:webrtc-camera`, `picture-entity` and `picture-glance`: a greyscale still every 5 minutes, with the time it was taken. Picture-glance keeps its row of entity icons.
- **Custom stacks and rows:** `custom:vertical-stack-in-card` (cards in one frame), `custom:multiple-entity-row` (extra labelled values on a row, as a row or a card) and `custom:banner-card`.
- Cards in a sections row keep their own height instead of stretching to the tallest.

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
