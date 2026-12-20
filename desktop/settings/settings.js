// Einstellungsfenster der Desktop-Version.
// Baut sich aus ../web/LivelyProperties.json (+ .loc.json für Deutsch) auf,
// genau wie Livelys Menü. Werte kommen vom Programm, Änderungen gehen sofort zurück.
"use strict"

const host = window.chrome && window.chrome.webview
const T = {
  de: { reset: "Auf Standard zurücksetzen", confirm: "Alle Einstellungen auf Standard zurücksetzen? Der aktuelle Stand wird vorher gesichert.", saved: "Gespeichert", general: "Allgemein" },
  en: { reset: "Reset to defaults", confirm: "Reset all settings to defaults? The current state is backed up first.", saved: "Saved", general: "General" },
}
let lang = "en"
let props = null
let loc = {}
let values = {}
let files = {}
let hidden = new Set()
let savedTimer = 0

function send(msg) {
  if (host) host.postMessage(msg)
}

function text(key, field) {
  const l = loc[key]
  if (l && l[field] !== undefined) return l[field]
  return props[key][field]
}

function flashSaved() {
  const el = document.getElementById("saved")
  el.textContent = "✓ " + T[lang].saved
  clearTimeout(savedTimer)
  savedTimer = setTimeout(() => (el.textContent = ""), 1500)
}

function setValue(key, value) {
  values[key] = value
  send({ set: [key, value] })
  flashSaved()
}

function el(tag, cls, txt) {
  const e = document.createElement(tag)
  if (cls) e.className = cls
  if (txt !== undefined) e.textContent = txt
  return e
}

function addHelp(row, key) {
  const help = text(key, "help")
  if (help) row.appendChild(el("div", "help", help))
}

function buildControl(key, def) {
  const row = el("div", "row")
  const title = text(key, "text") || key
  const value = values[key] !== undefined ? values[key] : def.value

  switch (def.type) {
    case "slider": {
      row.appendChild(el("label", "title", title))
      const wrap = el("div", "slider")
      const input = document.createElement("input")
      input.type = "range"
      input.min = def.min
      input.max = def.max
      input.step = def.step || 1
      input.value = value
      const out = el("output", "", String(value))
      input.addEventListener("input", () => {
        out.textContent = input.value
        setValue(key, Number(input.value))
      })
      wrap.append(input, out)
      row.appendChild(wrap)
      break
    }
    case "checkbox": {
      const lab = el("label", "check")
      const input = document.createElement("input")
      input.type = "checkbox"
      input.checked = !!value
      input.addEventListener("change", () => setValue(key, input.checked))
      lab.append(input, el("span", "", title))
      row.appendChild(lab)
      break
    }
    case "dropdown": {
      row.appendChild(el("label", "title", title))
      const sel = document.createElement("select")
      const items = text(key, "items") || def.items
      items.forEach((item, i) => {
        const o = el("option", "", item)
        o.value = String(i)
        sel.appendChild(o)
      })
      sel.value = String(value)
      sel.addEventListener("change", () => setValue(key, Number(sel.value)))
      row.appendChild(sel)
      break
    }
    case "folderDropdown": {
      row.appendChild(el("label", "title", title))
      const sel = document.createElement("select")
      const list = files[key] || []
      for (const f of list) {
        const o = el("option", "", f.split("\\").pop())
        o.value = f
        sel.appendChild(o)
      }
      sel.value = value
      sel.addEventListener("change", () => setValue(key, sel.value))
      row.appendChild(sel)
      break
    }
    case "color": {
      row.appendChild(el("label", "title", title))
      const input = document.createElement("input")
      input.type = "color"
      input.value = /^#[0-9a-f]{6}$/i.test(value) ? value : "#ffffff"
      input.addEventListener("input", () => setValue(key, input.value))
      row.appendChild(input)
      break
    }
    case "button": {
      row.appendChild(el("label", "title", title))
      const b = el("button", "action", text(key, "value") || def.value)
      b.type = "button"
      b.addEventListener("click", () => send({ button: key }))
      row.appendChild(b)
      break
    }
    default:
      return null
  }
  addHelp(row, key)
  return row
}

function build() {
  const tabs = document.getElementById("tabs")
  const content = document.getElementById("content")
  tabs.replaceChildren()
  content.replaceChildren()

  let group = null
  const groups = []
  const newGroup = (name) => {
    group = el("section", "group")
    const btn = el("button", "", name)
    btn.type = "button"
    const index = groups.length
    btn.addEventListener("click", () => show(index))
    groups.push({ section: group, button: btn })
    tabs.appendChild(btn)
    content.appendChild(group)
  }

  for (const [key, def] of Object.entries(props)) {
    if (hidden.has(key)) continue
    if (def.type === "label") {
      const v = String(text(key, "value") || "")
      if (v.includes("━")) {
        // Gruppen-Überschrift "━━━ 1 · STIL ━━━" → Reiter
        const name = v.replace(/━/g, "").trim()
        newGroup(name.charAt(0) + name.slice(1).toLowerCase().replace(/(^|[\s·&])(\p{L})/gu, (m) => m.toUpperCase()))
      } else {
        if (!group) newGroup(T[lang].general)
        group.appendChild(v.length < 60 && v.endsWith(":") ? el("div", "sub", v.slice(0, -1)) : el("div", "hint", v))
      }
      continue
    }
    if (!group) newGroup(T[lang].general)
    const row = buildControl(key, def)
    if (row) group.appendChild(row)
  }

  function show(i) {
    groups.forEach((g, j) => {
      g.section.classList.toggle("active", i === j)
      g.button.classList.toggle("active", i === j)
    })
    try { sessionStorage.setItem("tab", String(i)) } catch (e) {}
  }
  let start = 0
  try { start = Math.min(groups.length - 1, Number(sessionStorage.getItem("tab")) || 0) } catch (e) {}
  show(start)
}

async function init(data) {
  lang = data.lang === "de" ? "de" : "en"
  values = data.values || {}
  files = data.files || {}
  hidden = new Set(data.hidden || [])
  document.documentElement.lang = lang
  document.getElementById("version").textContent = data.version ? "v" + data.version : ""
  const reset = document.getElementById("reset")
  reset.textContent = T[lang].reset
  reset.onclick = () => {
    if (confirm(T[lang].confirm)) send({ reset: true })
  }
  props = await (await fetch("../web/LivelyProperties.json", { cache: "no-store" })).json()
  // Zusätzliche Regler der Desktop-Version (Szene)
  try {
    Object.assign(props, await (await fetch("DesktopProperties.json", { cache: "no-store" })).json())
  } catch (e) {}
  loc = {}
  if (lang === "de") {
    for (const f of ["../web/LivelyProperties.loc.json", "DesktopProperties.loc.json"]) {
      try {
        const l = await (await fetch(f, { cache: "no-store" })).json()
        Object.assign(loc, (l.Languages && l.Languages.de) || {})
      } catch (e) {}
    }
  }
  build()
}

if (host) {
  host.addEventListener("message", (e) => {
    if (e.data && e.data.init) init(e.data.init)
  })
}
