// SuperHA: e-ink toggle for Home Assistant dashboards.
//
// Loaded on dashboard pages as a dashboard resource (the SuperHA add-on panel adds it). It puts a
// button in the dashboard header that cycles: normal → side by side → e-ink only. The e-ink
// picture comes from the SuperHA add-on, which draws it with the same code as the Supernote app,
// so it's exactly what the tablet shows. Admin users only (images come through add-on ingress).
//
// This file hooks into HA's frontend layout, which isn't a stable API: if HA moves things around,
// the button falls back to a floating one and the panel keeps working.

(() => {
  if (window.__superhaEink) return;

  const MODES = ["normal", "side", "eink"];
  const LABELS = {
    normal: "E-ink preview (off)",
    side: "E-ink preview: side by side",
    eink: "E-ink preview: e-ink only",
  };
  // mdi:tablet (landscape outline)
  const ICON = "M19,18H5V6H19M21,4H3C1.89,4 1,4.89 1,6V18A2,2 0 0,0 3,20H21A2,2 0 0,0 23,18V6C23,4.89 22.1,4 21,4Z";
  const PANEL_ID = "superha-eink-panel";
  const BUTTON_ID = "superha-eink-toggle";

  const store = {
    get(key, fallback) {
      try { return localStorage.getItem("superha-" + key) ?? fallback; } catch { return fallback; }
    },
    set(key, value) {
      try { localStorage.setItem("superha-" + key, value); } catch { /* private mode */ }
    },
  };

  class EinkToggle {
    constructor() {
      this.mode = MODES.includes(store.get("mode")) ? store.get("mode") : "normal";
      this.device = store.get("device", "nomad");
      this.orientation = store.get("orientation", "portrait");
      this.greys = store.get("greys", "1") === "1";
      this.ingress = null;        // e.g. /api/hassio_ingress/<token>
      this.session = null;
      this.page = null;           // { dashboard, view }
      this.events = null;
      this.loading = false;
      this.pending = false;
      this.status = "";
      this.pageIndex = 0;          // page of the e-ink view being shown
      this.pageCount = 1;
      this.objectUrl = null;
      setInterval(() => this.tick(), 1000);
      setInterval(() => this.keepSession(), 60_000);
      this.tick();
    }

    get hass() {
      return document.querySelector("home-assistant")?.hass;
    }

    // ---- Where are we? ----

    currentPage() {
      const hass = this.hass;
      const parts = location.pathname.split("/").filter(Boolean);
      if (!hass || parts.length === 0) return null;
      const panel = hass.panels?.[parts[0]];
      if (panel?.component_name !== "lovelace") return null;
      return { dashboard: parts[0] === "lovelace" ? "" : parts[0], view: parts[1] ?? "" };
    }

    lovelaceHost() {
      const main = document.querySelector("home-assistant")?.shadowRoot?.querySelector("home-assistant-main");
      return main?.shadowRoot?.querySelector("ha-panel-lovelace") ?? null;
    }

    huiRoot() {
      return this.lovelaceHost()?.shadowRoot?.querySelector("hui-root") ?? null;
    }

    /** The scrolling view area under HA's fixed header; narrowing it makes room for the panel. */
    viewContainer() {
      return this.huiRoot()?.shadowRoot?.querySelector("#view") ?? null;
    }

    // ---- Main loop: keep the button, panel and layout in step with the page ----

    tick() {
      const page = this.hass?.user?.is_admin ? this.currentPage() : null;
      if (!page) {
        this.teardown();
        return;
      }

      this.ensureButton();
      if (this.mode === "normal") {
        this.removePanel();
        return;
      }

      const changed = !this.page || this.page.dashboard !== page.dashboard || this.page.view !== page.view;
      if (changed) this.pageIndex = 0;
      this.page = page;
      this.ensurePanel();
      this.layout();
      if (changed) {
        if (this.ingress) this.listen(); // updates for the view now showing
        this.refresh();
      }
    }

    teardown() {
      this.page = null;
      this.removePanel();
      document.getElementById(BUTTON_ID)?.remove();
    }

    // ---- The header button ----

    ensureButton() {
      const actions = this.huiRoot()?.shadowRoot?.querySelector(".action-items");
      let button = (actions ?? document).querySelector?.("#" + BUTTON_ID) ?? document.getElementById(BUTTON_ID);

      if (actions && button && !actions.contains(button)) {
        button.remove(); // was the floating fallback; the header is back
        button = null;
      }

      if (!button) {
        button = document.createElement("ha-icon-button");
        button.id = BUTTON_ID;
        button.path = ICON;
        button.addEventListener("click", (e) => {
          e.stopPropagation();
          this.setMode(MODES[(MODES.indexOf(this.mode) + 1) % MODES.length]);
        });
        if (actions) {
          actions.prepend(button);
        } else {
          Object.assign(button.style, {
            position: "fixed", right: "16px", bottom: "16px", zIndex: 6, borderRadius: "50%",
            background: "var(--card-background-color, #fff)", boxShadow: "0 2px 8px rgba(0,0,0,.3)",
          });
          document.body.append(button);
        }
      }

      button.label = LABELS[this.mode];
      button.title = LABELS[this.mode];
      button.style.color = this.mode === "normal" ? "" : "var(--primary-color)";
    }

    setMode(mode) {
      this.mode = mode;
      store.set("mode", mode);
      this.tick();
    }

    // ---- The e-ink panel ----

    ensurePanel() {
      if (document.getElementById(PANEL_ID)) return;

      const panel = document.createElement("div");
      panel.id = PANEL_ID;
      panel.innerHTML = `
        <style>
          #${PANEL_ID} { position: fixed; top: 56px; right: 0; bottom: 0; z-index: 4; display: flex; flex-direction: column;
            background: var(--secondary-background-color, #f4f4f4); border-left: 1px solid var(--divider-color, #ddd);
            color: var(--primary-text-color, #222); font-family: var(--paper-font-body1_-_font-family, system-ui, sans-serif); }
          #${PANEL_ID} .bar { display: flex; flex-wrap: wrap; gap: 8px 12px; align-items: center; padding: 10px 14px;
            border-bottom: 1px solid var(--divider-color, #ddd); font-size: 13px; }
          #${PANEL_ID} select { font: inherit; color: inherit; background: var(--card-background-color, #fff);
            border: 1px solid var(--divider-color, #ccc); border-radius: 6px; padding: 4px 6px; }
          #${PANEL_ID} label { display: flex; align-items: center; gap: 5px; }
          #${PANEL_ID} .pager { display: none; align-items: center; gap: 6px; }
          #${PANEL_ID} .pager.shown { display: flex; }
          #${PANEL_ID} .pager button { font: inherit; font-size: 16px; line-height: 1; width: 28px; height: 28px; border-radius: 6px;
            cursor: pointer; color: inherit; background: var(--card-background-color, #fff); border: 1px solid var(--divider-color, #ccc); }
          #${PANEL_ID} .pager button:disabled { opacity: .35; cursor: default; }
          #${PANEL_ID} .status { margin-left: auto; color: var(--secondary-text-color, #777); font-size: 12px; }
          #${PANEL_ID} .stage { flex: 1; min-height: 0; display: flex; align-items: center; justify-content: center; padding: 16px; }
          #${PANEL_ID} .frame { background: #262626; padding: 12px; border-radius: 16px; box-shadow: 0 6px 24px rgba(0,0,0,.25);
            max-width: 100%; max-height: 100%; display: flex; }
          #${PANEL_ID} img { display: block; max-width: 100%; max-height: calc(100vh - 56px - 56px - 56px); background: #fff;
            border-radius: 3px; cursor: pointer; }
          #${PANEL_ID} .message { padding: 24px; text-align: center; color: var(--secondary-text-color, #777); }
        </style>
        <div class="bar">
          <select class="device"><option value="nomad">Nomad</option><option value="manta">Manta</option></select>
          <select class="orientation"><option value="portrait">Portrait</option><option value="landscape">Landscape</option></select>
          <label><input type="checkbox" class="greys"> 16 greys</label>
          <span class="pager"><button type="button" class="prev" aria-label="Previous page">‹</button><span class="page"></span><button type="button" class="next" aria-label="Next page">›</button></span>
          <span class="status"></span>
        </div>
        <div class="stage"><div class="frame"><img alt="E-ink preview"></div></div>`;

      const $ = (sel) => panel.querySelector(sel);
      $("select.device").value = this.device;
      $("select.orientation").value = this.orientation;
      $("input.greys").checked = this.greys;
      $("select.device").addEventListener("change", (e) => { this.device = e.target.value; store.set("device", this.device); this.pageIndex = 0; this.refresh(); });
      $("select.orientation").addEventListener("change", (e) => { this.orientation = e.target.value; store.set("orientation", this.orientation); this.pageIndex = 0; this.refresh(); });
      $("button.prev").addEventListener("click", () => this.turn(-1));
      $("button.next").addEventListener("click", () => this.turn(+1));
      $("input.greys").addEventListener("change", (e) => { this.greys = e.target.checked; store.set("greys", this.greys ? "1" : "0"); this.refresh(); });

      $("img").addEventListener("click", (e) => this.tap(e));

      document.body.append(panel);
      this.connect();
    }

    removePanel() {
      document.getElementById(PANEL_ID)?.remove();
      const view = this.viewContainer();
      if (view) view.style.marginRight = "";
      this.events?.close();
      this.events = null;
    }

    /** Side by side: the dashboard narrows to make room. E-ink only: the panel covers the dashboard. */
    layout() {
      const panel = document.getElementById(PANEL_ID);
      const host = this.lovelaceHost();
      if (!panel || !host) return;

      const left = host.getBoundingClientRect().left; // right edge of HA's sidebar
      const available = window.innerWidth - left;
      const view = this.viewContainer();
      if (this.mode === "side") {
        const width = Math.round(Math.min(Math.max(available * 0.45, 340), 800));
        panel.style.left = "";
        panel.style.width = width + "px";
        if (view) view.style.marginRight = width + "px";
      } else {
        panel.style.left = left + "px";
        panel.style.width = "";
        if (view) view.style.marginRight = "";
      }
    }

    setStatus(text) {
      this.status = text;
      const el = document.querySelector(`#${PANEL_ID} .status`);
      if (el) el.textContent = text;
    }

    // ---- Talking to the add-on through HA ingress ----

    async connect() {
      try {
        await this.ensureIngress();
        this.setStatus("Live");
        this.listen();
        this.refresh();
      } catch (err) {
        this.showMessage(err.message || String(err));
      }
    }

    // Updates only for this view: the add-on sends one when something on it changes (and once a
    // minute for the clock), not for every state change in HA.
    listen() {
      this.events?.close();
      const query = new URLSearchParams({ dashboard: this.page?.dashboard ?? "", view: this.page?.view ?? "" });
      this.events = new EventSource(`${this.ingress}/events?${query}`);
      this.events.onmessage = () => this.refresh();
      this.events.onerror = () => this.setStatus("Reconnecting…");
      this.events.onopen = () => this.setStatus("Live");
    }

    async ensureIngress() {
      if (this.ingress && this.session) return;
      const hass = this.hass;
      const addons = await hass.callWS({ type: "supervisor/api", endpoint: "/addons", method: "get" });
      const addon = (addons.addons ?? addons).find((a) => a.slug === "superha" || a.slug.endsWith("_superha"));
      if (!addon) throw new Error("The SuperHA add-on isn't installed.");
      const info = await hass.callWS({ type: "supervisor/api", endpoint: `/addons/${addon.slug}/info`, method: "get" });
      if (info.state !== "started") throw new Error("The SuperHA add-on isn't running. Start it to see the e-ink preview.");
      this.ingress = info.ingress_entry.replace(/\/$/, "");
      await this.newSession();
    }

    async newSession() {
      const result = await this.hass.callWS({ type: "supervisor/api", endpoint: "/ingress/session", method: "post" });
      this.session = result.session;
      const secure = location.protocol === "https:" ? ";Secure" : "";
      document.cookie = `ingress_session=${this.session};path=/api/hassio_ingress/;SameSite=Strict${secure}`;
    }

    async keepSession() {
      if (!this.session || !document.getElementById(PANEL_ID)) return;
      try {
        await this.hass.callWS({
          type: "supervisor/api", endpoint: "/ingress/validate_session", method: "post", data: { session: this.session },
        });
      } catch {
        await this.newSession().catch(() => {});
      }
    }

    query() {
      return new URLSearchParams({
        dashboard: this.page?.dashboard ?? "",
        view: this.page?.view ?? "",
        device: this.device,
        orientation: this.orientation,
        eink: this.greys,
      });
    }

    // Fetched rather than set as <img src> so the page number and count can be read from the headers.
    async refresh() {
      const img = document.querySelector(`#${PANEL_ID} img`);
      if (!img || !this.ingress) return;
      if (this.loading) { this.pending = true; return; }
      this.loading = true;
      try {
        const query = this.query();
        query.set("page", this.pageIndex);
        const r = await fetch(`${this.ingress}/render.png?${query}&t=${Date.now()}`);
        if (!r.ok) throw new Error(r.statusText);
        this.pageIndex = +(r.headers.get("X-SuperHA-Page") || 0);
        this.pageCount = +(r.headers.get("X-SuperHA-Pages") || 1);
        const url = URL.createObjectURL(await r.blob());
        img.hidden = false;
        document.querySelector(`#${PANEL_ID} .message`)?.remove();
        img.src = url;
        if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
        this.objectUrl = url;
        this.showPager();
      } catch {
        this.setStatus("Couldn't load the preview");
      }
      this.loading = false;
      if (this.pending) { this.pending = false; this.refresh(); }
    }

    showPager() {
      const pager = document.querySelector(`#${PANEL_ID} .pager`);
      if (!pager) return;
      pager.classList.toggle("shown", this.pageCount > 1);
      pager.querySelector(".page").textContent = `${this.pageIndex + 1} / ${this.pageCount}`;
      pager.querySelector(".prev").disabled = this.pageIndex <= 0;
      pager.querySelector(".next").disabled = this.pageIndex >= this.pageCount - 1;
    }

    turn(delta) {
      this.pageIndex = Math.max(0, Math.min(this.pageCount - 1, this.pageIndex + delta));
      this.refresh();
    }

    async tap(e) {
      const img = e.currentTarget;
      const x = (e.offsetX * img.naturalWidth) / img.clientWidth;
      const y = (e.offsetY * img.naturalHeight) / img.clientHeight;
      const r = await fetch(`${this.ingress}/api/tap`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          dashboard: this.page?.dashboard ?? "", view: this.page?.view ?? "",
          device: this.device, orientation: this.orientation, x, y, page: this.pageIndex,
        }),
      });
      const result = await r.json().catch(() => ({}));
      if (typeof result.viewPath === "string") this.navigate(result.viewPath);
      else if (typeof result.page === "number" && result.page !== this.pageIndex) { this.pageIndex = result.page; this.refresh(); }
      // The state change normally arrives as an update; this catches anything the view doesn't watch.
      if (result.tapped) setTimeout(() => this.refresh(), 1500);
    }

    // A tab in the e-ink header was tapped: move HA itself to that view, the way HA's own tabs do,
    // and the preview follows on the next tick.
    navigate(viewPath) {
      const dashboard = this.page?.dashboard || "lovelace";
      history.pushState(null, "", `/${dashboard}/${encodeURIComponent(viewPath)}`);
      window.dispatchEvent(new CustomEvent("location-changed", { detail: { replace: false } }));
    }

    showMessage(text) {
      const stage = document.querySelector(`#${PANEL_ID} .stage`);
      if (!stage) return;
      stage.querySelector("img").hidden = true;
      stage.querySelector(".message")?.remove();
      const message = document.createElement("div");
      message.className = "message";
      message.textContent = text;
      stage.append(message);
      this.setStatus("");
    }
  }

  window.__superhaEink = new EinkToggle();
})();
