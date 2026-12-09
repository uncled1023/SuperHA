# Changelog

## 0.10.1

- **The tablet app has its own icon.** It used to have the .NET template's white-on-purple icon, which was blank in the Supernote's apps list. The new one is a black tablet outline with a house on its screen, sized like the Supernote's own icons.

## 0.10.0

- **Screensaver, tested on a Nomad.** While the tablet is idle on its charger, it shows the live board instead of the sleep screen: taps work, and a long-press goes back to the Supernote. Settings has a new **Screensaver** section to turn it on, try it, and see how long the tablet waits first. Switching it from the app needs one permission, granted once over adb (the command is shown in Settings and in docs/screensaver.md).

## 0.9.1

- **The live preview no longer redraws every second.** It was told about every state change in HA, and a real HA changes something about once a second, so an open preview re-rendered constantly. Now it's only told when something on the view it shows changes (and once a minute, for the clock), both beside HA's dashboard and in the add-on's panel. After a tap it refreshes once more, in case the change isn't one the view watches.
- On the tablet, an area card now redraws as soon as one of the area's lights or switches changes, not at the next minute.

## 0.9.0

- **View tabs.** A dashboard with more than one view shows them as tabs in the header, the current one filled black: tap another to go there. The tablet remembers it (the screensaver shows the same view), and on HA's own dashboard page the e-ink preview moves HA to that view. When the tabs don't fit, the header shows "‹ View ›" to step through them.
- **Settings gear** next to the clock on the tablet. Long-press still works too; in the screensaver the gear leaves it for Settings.

## 0.8.1

- **Energy distribution** matches HA's: a low-carbon node above the grid (with CO2 Signal), and gas and water beside the home when they're tracked.
- **Sources table** matches HA's "Totals": each statistic under its own name, returned energy and compensation as minus, and a grid total row. The overall total cost only appears when costs come from more than one kind (grid and gas).
- Sankey labels shorten the device name, never the kWh.
- Devices graph: the name column is as wide as the names need (up to half the card), so similar names stay apart.
- `statistics-graph` bars show the total over the period in the legend, not the meter's lifetime reading.
- Names on statistic and light cards shrink a little before they're cut short; an area card without sensors centres its name.
- Energy graphs for a source you don't have (solar, gas, water, devices) are now a short card saying so, instead of a full-height empty chart, and the message wraps instead of being cut off.
- The carbon gauge reads "Low-carbon electricity consumed", as HA's does, and gauge captions shrink to fit two lines.

## 0.8.0

- **The rest of the energy cards**, so every card on HA's energy dashboard now has an e-ink version (today, like the others):
  - `energy-solar-graph`: solar production per hour, with a forecast integration's forecast as a dashed line.
  - `energy-gas-graph` and `energy-water-graph`: use per hour in the meter's own unit (m³, L...), with the total and cost.
  - `energy-devices-graph`: each tracked device's total as a bar, biggest first (nested devices in grey).
  - `energy-devices-detail-graph`: use per hour split by device: the four biggest get their own fill, then the other devices, then "Untracked".
  - `energy-sources-table`: every source's energy and cost, money back from the grid as minus, and the total cost today. Costs come from the cost statistic set in HA, or the one HA makes from a price.
  - The four gauges: self-sufficiency, solar used at home, low-carbon energy used (needs the CO2 Signal / Electricity Maps integration) and grid neutrality (filled from the middle, towards "Taken" or "Returned").

## 0.7.0

- **Everyday cards.** Twelve more of HA's built-in cards now have e-ink versions:
  - `clock`: digital or analog, small, medium or large, with `time_format` and `time_zone`. No seconds, since the board redraws once a minute.
  - `light`: a dial filled to the brightness, the icon in the middle to toggle, and −/+ to step 10 %.
  - `humidifier`: like the thermostat: target and current humidity, −/+ for the target, and a power button.
  - `media-control`: greyscale artwork, title and artist, progress, and previous / play-pause / next / power for what the player supports.
  - `plant-status`: the plant's readings, with the ones HA flags as a problem drawn inverted and named.
  - `alarm-panel`: the state, and arm or disarm buttons. There's no keypad on the board, so an action that needs the code is shown greyed and isn't tappable.
  - `statistic`: one long-term statistic over the card's period (this month's energy, this week's lowest temperature...).
  - `statistics-graph`: means as a line over the shaded min–max range, totals as bars per day (or hour, week, month).
  - `todo-list` and `shopping-list`: open items with boxes to tick (a tap completes the item), due dates, and completed items struck through unless `hide_completed`.
  - `logbook`: recent changes in HA's own words ("opened", "detected motion", "left home") with how long ago.
  - `area`: the area's temperature and humidity, motion and leak alerts, and one button per lights / fans / switches that turns them all off (or on).
  - `entity-filter`: only the entities that pass `state_filter` (all of HA's operators) or `conditions`, in its inner card.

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
