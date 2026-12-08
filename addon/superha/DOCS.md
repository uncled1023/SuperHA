# SuperHA

Shows your Home Assistant dashboards the way the **SuperHA** app draws them on a Supernote e-ink tablet: same layout, same fonts, same 16 shades of grey. It uses the same drawing code as the tablet app, so what you see here is what the tablet shows.

## Using it

Open **SuperHA** in the sidebar, then pick:

- **Dashboard** and **View**: any dashboard you've built in HA. A dedicated one for the tablet is easiest.
- **Device** and **Orientation**: Supernote Nomad or Manta, upright or on its side.
- **16 greys**: snaps the image to the panel's grey levels, so you see what e-ink will really show.

The preview redraws itself when states change or when you save the dashboard, so you can keep it open next to the dashboard editor. Clicking a light or switch toggles it for real, exactly as a tap on the tablet would.

## What's drawn

Native e-ink versions of `entities`, `glance`, `tile`, `button`, `heading`, `markdown`, `entity`/`sensor`, `gauge`, `thermostat`, `vertical-stack`, `horizontal-stack`, `grid` and `conditional`, in masonry, sections and panel views. Any other card, including custom cards, is shown as a plain list of the entities it uses, labelled with its type, so nothing disappears.

## Notes

- Strategy-generated dashboards (the default auto-generated Overview) have no config to read. Take control of the dashboard in HA, or make a new one.
- The add-on only talks to Home Assistant through the Supervisor. It opens no ports on your network.
