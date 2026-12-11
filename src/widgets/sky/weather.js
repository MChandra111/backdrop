// The weather picture: the next 12 hours as one landscape, left = now. Clouds, rain, snow, fog and
// nightfall stand where their hour is, and the hilltops rise and fall with the temperature.
// Pure drawing: gets the host's answer (WeatherPicture.Payload) and a size, returns an element.
//
// Everything that moves is its own small layer (an <svg> or a tiled <div>) animated as a whole with
// transform/opacity; animating shapes inside one big SVG would repaint it on every frame.

const PALETTE = {
  sunroom: {
    sky: {
      clear: ["#9fd8da", "#fdf0c8"], cloud: ["#bccfca", "#ece5cf"], rain: ["#93b3b7", "#d0d8ca"], storm: ["#607c88", "#b1b3a6"],
      snow: ["#c3d6d8", "#f5f0e2"], fog: ["#ccd5cd", "#ece7d8"], twilight: ["#e7a68c", "#fbdca2"], night: ["#23505c", "#639691"],
    },
    hill: { day: ["#9fcfa9", "#74b39a"], night: ["#3f7672", "#2c5f5e"], snow: ["#fdfbf3", "#dfe9e4"], snownight: ["#b9d0cd", "#86aaa9"] },
    cloud: { soft: "#fffdf6", dark: "#8fa3a6", storm: "#5d727c" },
    drop: "#4f8f9c", nightDrop: "#bfe3dd", fog: "#fffdf5", dayInk: "#1d3b38",
  },
  dusk: {
    sky: {
      clear: ["#34868a", "#e2cb8f"], cloud: ["#376566", "#80968a"], rain: ["#234d56", "#54796f"], storm: ["#142f3a", "#3d5b5d"],
      snow: ["#43696f", "#a3b6aa"], fog: ["#46696a", "#8b9d90"], twilight: ["#80535b", "#e3a271"], night: ["#0b2732", "#205451"],
    },
    hill: { day: ["#3f8072", "#2b655d"], night: ["#143f42", "#0e3135"], snow: ["#c9d8d1", "#9db4ae"], snownight: ["#7f9d9b", "#5b7c7c"] },
    cloud: { soft: "#d9ddca", dark: "#6d8987", storm: "#36525b" },
    drop: "#bfe3dd", nightDrop: "#bfe3dd", fog: "#c8d2c5", dayInk: "#fff8e2",
  },
};
const CREAM = "#fff8e2", DARK = "#1d3b38";
const TREE = { day: "#5ba183", night: "#2f6b60" };

const wet = (h) => h.kind === "rain" || h.kind === "storm" || h.kind === "snow";
const open = (h) => h.kind === "clear" || h.kind === "partly"; // sun or moon can be seen
const isNight = (h) => h.light === "night";
const skyOf = (h) => h.kind === "storm" ? "storm" : isNight(h) ? "night" : !open(h) ? h.kind : h.light === "twilight" ? "twilight" : "clear";
const n = (v) => Math.round(v * 10) / 10;

export function landscape(answer, mood, W, H) {
  const p = PALETTE[mood] ?? PALETTE.sunroom;
  const hours = answer.hours;
  const now = hours[0];
  const u = Math.min(1.6, Math.max(0.55, Math.min(H / 300, W / 330))); // size of the drawn things
  const nowW = Math.min(W * 0.3, 130 * Math.max(1, u));               // "now" gets more room than the hours after it
  const step = (W - nowW) / (hours.length - 1);
  const X = (i) => (i ? nowW + (i - 0.5) * step : nowW / 2);
  const left = (i) => (i ? nowW + (i - 1) * step : 0);
  const band = H - 30;                               // top of the front strip with the hour labels
  const skyY = 48 * u;                               // where clouds hang

  const temps = hours.map((h) => h.temp);
  const low = Math.min(...temps), span = Math.max(8, Math.max(...temps) - low);
  const Y = (t) => band - H * (0.13 + 0.17 * ((t - low) / span));

  const box = el("div", "land");

  // ---- sky, stars, moon (never move)
  const stops = (f) => hours.map((h, i) => `<stop offset="${n((X(i) / W) * 100)}%" stop-color="${f(h)}"/>`).join("");
  let back = `<defs><linearGradient id="a">${stops((h) => p.sky[skyOf(h)][0])}</linearGradient>
    <linearGradient id="b">${stops((h) => p.sky[skyOf(h)][1])}</linearGradient>
    <linearGradient id="f" x2="0" y2="1"><stop stop-color="#fff" stop-opacity="0"/><stop offset=".75" stop-color="#fff"/></linearGradient>
    <mask id="m"><rect width="${W}" height="${H}" fill="url(#f)"/></mask></defs>
    <rect width="${W}" height="${H}" fill="url(#a)"/><rect width="${W}" height="${H}" fill="url(#b)" mask="url(#m)"/>`;
  let twinkle = "";
  hours.forEach((h, i) => {
    if (!isNight(h) || !open(h)) return;
    const w = i ? step : nowW, count = Math.max(2, Math.round(w / (h.kind === "partly" ? 26 : 14)));
    for (let s = 0; s < count; s++) {
      const star = `<circle cx="${n(left(i) + rnd(i * 31 + s) * w)}" cy="${n(8 + rnd(i * 17 + s + 50) * H * 0.42)}" r="${n(0.8 + rnd(s + i) * 1.1)}" fill="#fff4cf"/>`;
      if (s % 3) back += star; else twinkle += star;
    }
  });
  for (const run of runs(hours, (h) => isNight(h) && open(h) && h.moon)) {
    const i = run.from === 0 ? 0 : Math.round((run.from + run.to) / 2);
    back += moon(i ? Math.min(X(i), W - 26) : nowW * 0.7, skyY * 0.95, (i ? 13 : 20) * u, answer.moonLit, answer.waxing);
  }
  box.append(svg(W, H, back));
  if (twinkle) box.append(svg(W, H, twinkle, "twinkle"));

  // ---- sun: one per sunny stretch, so it visibly comes back after the rain; low at sunrise/sunset
  for (const light of ["day", "twilight"]) {
    for (const run of runs(hours, (h) => h.light === light && open(h))) {
      const i = run.from === 0 ? 0 : Math.round((run.from + run.to) / 2);
      const r = (i ? 12 : 23) * u, lowSun = light === "twilight";
      sun(box, i ? X(i) : nowW * 0.66, lowSun ? Y(temps[i]) - r * 0.5 : skyY * (i ? 0.95 : 1.1), r, lowSun ? "#f7a861" : "#f9cf68", !lowSun);
    }
  }

  // ---- rain and snow: a tile that slides down inside a clipped band
  for (const run of runs(hours, wet, (h) => `${h.kind}${h.heavy}${isNight(h)}`)) {
    const h = hours[run.from], x = left(run.from), w = left(run.to) + (run.to ? step : nowW) - x;
    const fall = el("div", "fall");
    Object.assign(fall.style, { left: `${x}px`, width: `${w}px`, top: `${skyY}px`, height: `${H - skyY - 20}px` });
    const drops = el("div", h.kind === "snow" ? "drops snow" : `drops ${h.kind}`);
    drops.style.backgroundImage = tile(h.kind === "snow", h.heavy, isNight(h) ? p.nightDrop : p.drop);
    fall.append(drops);
    box.append(fall);
  }

  // ---- clouds, in two layers that sway against each other
  const clouds = ["", ""];
  hours.forEach((h, i) => {
    if (h.kind === "clear" || h.kind === "fog") return;
    const colour = h.kind === "storm" ? p.cloud.storm : h.kind === "rain" ? p.cloud.dark : p.cloud.soft;
    const alpha = isNight(h) && !wet(h) ? 0.72 : 0.96;
    const y = skyY + (rnd(i) - 0.5) * 12 * u;
    if (i === 0) {
      if (h.kind === "partly") clouds[0] += cloud(nowW * 0.42, skyY * 1.3, 0.8 * u, colour, alpha);
      else {
        clouds[0] += cloud(nowW * 0.28, skyY, 1.05 * u, colour, alpha);
        clouds[1] += cloud(nowW * 0.74, skyY * 1.12, 0.92 * u, colour, alpha);
      }
    } else if (h.kind !== "partly" || i % 2) { // broken cloud: gaps between the clouds
      const s = (wet(h) ? 0.7 : h.kind === "cloud" ? 0.62 : 0.46) * u;
      clouds[i % 2] += cloud(X(i) + (h.kind === "partly" && i < hours.length - 1 ? step * 0.4 : 0), h.kind === "partly" ? y + 8 * u : y, s, colour, alpha);
    }
  });
  clouds.forEach((c, i) => c && box.append(svg(W, H, c, i ? "sway back" : "sway")));

  for (const run of runs(hours, (h) => h.kind === "storm")) {
    const x = run.from ? (X(run.from) + X(run.to)) / 2 : nowW * 0.6, s = (run.from ? 0.9 : 1.3) * u;
    box.append(svg(W, H, `<path transform="translate(${n(x)} ${n(skyY * 1.45)}) scale(${n(s)})" d="M0 0l-9 20h8l-5 18 17-24h-9l6-14z" fill="#ffd866"/>`, "bolt"));
  }

  // ---- hills, trees, house, labels (never move)
  const ground = (h) => `${h.kind === "snow" ? "snow" : ""}${isNight(h) ? "night" : h.kind === "snow" ? "" : "day"}`;
  let front = `<defs><linearGradient id="h">${stops((h) => p.hill[ground(h)][0])}</linearGradient><linearGradient id="g">${stops((h) => p.hill[ground(h)][1])}</linearGradient></defs>`;
  const points = [[-10, Y(temps[0])], ...temps.map((t, i) => [X(i), Y(t)]), [W + 10, Y(temps.at(-1))]];
  let line = `M${points[0].map(n)}`;
  for (let i = 1; i < points.length; i++) {
    const [a, b] = [points[i - 1], points[i]], mid = n((a[0] + b[0]) / 2);
    line += `C${mid} ${n(a[1])} ${mid} ${n(b[1])} ${n(b[0])} ${n(b[1])}`;
  }
  front += `<path d="${line}V${H}H-10z" fill="url(#h)"/>`;
  for (const i of [3, 5, 8, 10]) {
    const h = hours[i];
    if (h) front += tree(X(i) + 5, Y(h.temp) + 10 * u, 0.75 * u, isNight(h) ? TREE.night : TREE.day, h.windy, h.kind === "snow");
  }
  front += house(nowW * 0.29, Y(now.temp) + 13 * u, 1.2 * u, isNight(now) || now.kind === "storm", now.kind === "snow");
  front += `<path d="M-10 ${band + 2}Q${W / 2} ${band - 9} ${W + 10} ${band + 2}V${H}H-10z" fill="url(#g)"/>`;
  const ink = (h) => (h.kind === "snow" ? DARK : isNight(h) ? CREAM : p.dayInk);
  front += label(nowW * 0.52, Y(now.temp) + 31 * u, `${now.temp}°`, Math.round(Math.max(20, 31 * u)), ink(now));
  front += label(14, H - 9, "Now", 14, ink(now));
  const every = Math.max(1, Math.ceil(52 / step)); // as many hours as fit without crowding
  for (let i = Math.max(2, every); i < hours.length; i += Math.max(3, every)) {
    const last = X(i) > W - 30;
    front += label(last ? W - 12 : X(i), H - 9, hourName(hours[i].at), 13, ink(hours[i]), last ? "end" : "middle");
  }
  box.append(svg(W, H, front));

  // ---- in front of the hills: fog and wind
  for (const run of runs(hours, (h) => h.kind === "fog")) {
    const x = left(run.from), w = left(run.to) + (run.to ? step : nowW) - x;
    let bars = "";
    for (let j = 0; j < 4; j++) {
      bars += `<rect x="${n(x - 14 + (j % 2) * 22)}" y="${n(H * (0.2 + j * 0.15))}" width="${n(w + 8)}" height="${n(15 * u)}" rx="${n(7.5 * u)}" fill="${p.fog}" opacity=".68"/>`;
    }
    box.append(svg(W, H, bars, "sway slow"));
  }
  let delay = 0;
  hours.forEach((h, i) => {
    if (!h.windy || i % 2) return;
    const s = (i ? 0.6 : 1.1) * u;
    const gust = svg(W, H, `<path transform="translate(${n(i ? X(i) - 16 : 14)} ${n(H * (i ? 0.3 + rnd(i) * 0.2 : 0.4))}) scale(${n(s)})" d="M0 0H46a9 9 0 1 0-9-9M10 9H66a8 8 0 1 1-8 8" fill="none" stroke="#fffdf6" stroke-width="4" stroke-linecap="round"/>`, "gust");
    gust.style.animationDelay = `${-(delay += 1.3)}s`;
    box.append(gust);
  });
  return box;
}

/** No picture to show: a sleeping cloud, so old or missing weather never looks like real weather. */
export function sleeping(W, H, head, text) {
  const box = el("div", "land asleep");
  const s = Math.min(1.5, H / 130), y = H * 0.36;
  box.append(svg(W, H, `<path d="M0 ${n(H - 10)}Q${W / 4} ${n(H - 26)} ${W / 2} ${n(H - 12)}T${W} ${n(H - 16)}" fill="none" stroke="var(--rail)" stroke-width="3" stroke-linecap="round" stroke-dasharray="7 9"/>`));
  box.append(svg(W, H, `<g transform="translate(${W / 2} ${n(y)}) scale(${n(s)})"><path d="M-34 14a13 13 0 0 1 2-26a19 19 0 0 1 36-9a15 15 0 0 1 25 12a12 12 0 0 1 3 23z" fill="var(--card-solid)" stroke="var(--ink-3)" stroke-width="2.5"/>
    <path d="M-14-2q4 4 8 0M6-2q4 4 8 0" fill="none" stroke="var(--ink-2)" stroke-width="2.5" stroke-linecap="round"/></g>`, "sway slow"));
  const words = el("div", "asleep-text");
  words.append(el("div", "asleep-head", head));
  if (text) words.append(el("div", "sub", text));
  box.append(words);
  return box;
}

// ---------------------------------------------------------------- pieces

/** Stretches of neighbouring hours that match (and share the same key, if one is given). */
function runs(hours, match, key = () => "") {
  const found = [];
  hours.forEach((h, i) => {
    if (!match(h)) return;
    const last = found.at(-1);
    if (last && last.to === i - 1 && last.key === key(h)) last.to = i;
    else found.push({ from: i, to: i, key: key(h) });
  });
  return found;
}

function sun(box, x, y, r, colour, rays) {
  const size = r * 4, half = size / 2;
  const at = (node) => { Object.assign(node.style, { left: `${n(x - half)}px`, top: `${n(y - half)}px`, width: `${n(size)}px`, height: `${n(size)}px` }); box.append(node); };
  at(svg(size, size, `<circle cx="${half}" cy="${half}" r="${n(r * 1.9)}" fill="#ffe08a" opacity=".28"/><circle cx="${half}" cy="${half}" r="${n(r)}" fill="${colour}"/>`));
  if (!rays) return;
  let lines = "";
  for (let i = 0; i < 10; i++) {
    const c = Math.cos((i * Math.PI) / 5), s = Math.sin((i * Math.PI) / 5);
    lines += `<line x1="${n(half + c * r * 1.3)}" y1="${n(half + s * r * 1.3)}" x2="${n(half + c * r * 1.6)}" y2="${n(half + s * r * 1.6)}"/>`;
  }
  at(svg(size, size, `<g stroke="#f7c95f" stroke-width="${n(r * 0.16)}" stroke-linecap="round">${lines}</g>`, "rays"));
}

/** The moon's real phase: the lit limb is a half circle, the shadow's edge half an ellipse.
 *  Waxing = lit on the right, as seen from the northern hemisphere. */
function moon(x, y, r, lit, waxing) {
  const edge = n(r * Math.abs(1 - 2 * lit));
  const shape = lit < 0.02 ? "" : `<path d="M0 ${-r}A${r} ${r} 0 0 1 0 ${r}A${edge} ${r} 0 0 ${lit < 0.5 ? 0 : 1} 0 ${-r}z" fill="#fdf0c4"/>`;
  return `<g transform="translate(${n(x)} ${n(y)}) rotate(${waxing ? 20 : -20}) scale(${waxing ? 1 : -1} 1)"><circle r="${n(r * 1.8)}" fill="#fdf0c4" opacity="${n(0.05 + lit * 0.12)}"/><circle r="${n(r)}" fill="#fdf0c4" opacity=".16"/>${shape}</g>`;
}

const cloud = (x, y, s, colour, alpha) =>
  `<g transform="translate(${n(x)} ${n(y)}) scale(${s.toFixed(2)})" fill="${colour}" opacity="${alpha}"><rect x="-34" y="-8" width="68" height="20" rx="10"/><circle cx="-13" cy="-9" r="14"/><circle cx="9" cy="-13" r="18"/><circle cx="24" cy="-4" r="11"/></g>`;

const tree = (x, y, s, colour, leaning, snowy) =>
  `<g transform="translate(${n(x)} ${n(y)}) scale(${s.toFixed(2)})${leaning ? " skewX(-16)" : ""}"><rect x="-2" y="-10" width="4" height="12" fill="#9b6f4e"/><ellipse cy="-22" rx="10" ry="15" fill="${colour}"/>${snowy ? '<path d="M-9-27a9.500 13 0 0 1 18 0q-5-4-9-1t-9 1z" fill="#fff"/>' : ""}</g>`;

const house = (x, y, s, lamps, snowy) => {
  const pane = lamps ? "#ffd866" : "#9fd0cd";
  return `<g transform="translate(${n(x)} ${n(y)}) scale(${s.toFixed(2)})"><rect x="12" y="-39" width="7" height="14" fill="#c17a5c"/><path d="M-18 0v-20h36v20z" fill="#fff3d8"/><path d="M-24-19L0-40 24-19z" fill="#e08a67"/>${snowy ? '<path d="M-15-27L0-40 15-27q-4 5-8 0t-7 0-7 0-8 0z" fill="#fff"/>' : ""}<rect x="-4" y="-13" width="9" height="13" rx="4" fill="#2f8f86"/><rect x="-14" y="-15" width="7" height="7" rx="1.500" fill="${pane}"/><rect x="8.500" y="-15" width="7" height="7" rx="1.500" fill="${pane}"/></g>`;
};

/** A 120 px square of drops or flakes that repeats seamlessly: golden-ratio steps spread them evenly,
 *  and what sticks out at the bottom is drawn again at the top. */
function tile(snow, heavy, colour) {
  const count = snow ? (heavy ? 26 : 16) : heavy ? 42 : 28;
  let shapes = "";
  for (let i = 0; i < count; i++) {
    const x = n(4 + ((i + rnd(i)) / count) * 112), top = n(((i * 0.618 + rnd(i + 99) * 0.12) % 1) * 120);
    for (const y of top > 104 ? [top, top - 120] : [top]) {
      shapes += snow ? `<circle cx="${x}" cy="${y + 4}" r="${n(1.4 + rnd(i + 7) * 1.2)}" fill="#fff"/>`
        : `<line x1="${x}" y1="${y + 2}" x2="${x - 2.5}" y2="${y + 12}" stroke="${colour}" stroke-width="1.8" stroke-linecap="round" opacity=".75"/>`;
    }
  }
  return `url("data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="120" height="120">${shapes}</svg>`)}")`;
}

const label = (x, y, text, size, colour, anchor = "start") =>
  `<text x="${n(x)}" y="${n(y)}" font-size="${size}" fill="${colour}" text-anchor="${anchor}">${text}</text>`;

const hourName = (ms) => new Date(ms).toLocaleTimeString(undefined, { hour: "numeric" });

/** Fixed "random" numbers: the same picture on every monitor and redraw. */
function rnd(i) {
  const v = Math.sin(i * 127.1 + 31.7) * 43758.5;
  return v - Math.floor(v);
}

function svg(w, h, inner, cls = "") {
  const holder = el("div", `layer ${cls}`);
  holder.innerHTML = `<svg width="${n(w)}" height="${n(h)}" viewBox="0 0 ${n(w)} ${n(h)}">${inner}</svg>`;
  return holder;
}

function el(tag, cls, text) {
  const e = document.createElement(tag);
  e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}
