// Sky: from 18:00 to 23:00 a clear yes/no for a stargazing trip tonight; the rest of the day the weather
// as a picture (weather.js). The host does all the work (forecasts, moon, choice of spot, when to switch:
// StargazingService.cs, WeatherService.cs) and posts a ready answer; this only draws it.
// Below it, meteor showers and other sky events from a week ahead, at any hour.
// No timers here: the host pushes on every change and whenever the desktop comes to the front.

import { landscape, sleeping } from "./weather.js";

const ISSUES = {
  closed: () => "The spot closes too early",
  homelate: (d) => `You'd be home after ${clock(d.homeBy)}`,
  rain: () => "Rain expected",
  cloud: (d) => `${d.cloud}% cloud`,
  haze: () => "Fog or haze",
  moon: (d) => `Bright moon (${d.moonLit}%) ${d.moonSets ? `until ${clock(d.moonSets)}` : "all night"}`,
  wind: () => "Very windy",
  daylight: () => "Not fully dark in time",
};

const PLAIN = {
  "no-home": ["Where is home?", "Set it in Settings → Sky to get tonight's answer."],
  "no-spot": ["No spot in reach tonight", "Raise the longest drive in Settings → Sky."],
  loading: ["Checking the sky…", ""],
  offline: ["Couldn't get the forecast", "Trying again soon."],
};

// What the sleeping cloud says when there is no weather to draw.
const ASLEEP = {
  "no-home": ["Where is home?", "Set it in Settings → Sky to see the weather."],
  loading: ["Looking outside…", ""],
  offline: ["No forecast right now", "Trying again soon."],
};

export function mount(root, ctx) {
  let message = null;
  let drawn = "";    // what is on screen; the same answer again must not restart its animations
  let pic = null;    // the weather picture's box, while it is the weather's turn
  let picKey = "";

  function draw() {
    const { answer, events, eventsRanOut } = message;
    const key = JSON.stringify(message);
    if (key !== drawn) {
      drawn = key;
      const isWeather = answer.mode === "weather";
      root.classList.toggle("weather", isWeather);
      // A full "yes" card only has room for the nearest event; the others for two.
      const strip = eventStrip(events.slice(0, answer.status === "yes" ? 1 : 2), eventsRanOut);
      if (isWeather) {
        pic = el("div", "pic");
        const below = el("div", "events");
        below.append(...strip);
        root.replaceChildren(pic, ...(strip.length ? [below] : []));
        size.disconnect();
        size.observe(pic);
      } else {
        pic = null;
        size.disconnect();
        const parts = evening(answer);
        const foot = parts.at(-1).classList.contains("foot") ? parts.pop() : null;
        root.replaceChildren(...parts, ...strip, ...(foot ? [foot] : []));
      }
      picKey = "";
    }
    if (pic) paint(answer);
  }

  /** The picture is drawn in real pixels, so it is redone when the widget's size or mood changes. */
  function paint(answer) {
    const w = pic.clientWidth, h = pic.clientHeight;
    const key = `${w}x${h} ${ctx.mood}`;
    if (w < 40 || h < 40 || key === picKey) return;
    picKey = key;
    pic.replaceChildren(answer.status === "ok" ? landscape(answer, ctx.mood, w, h) : sleeping(w, h, ...(ASLEEP[answer.status] ?? ASLEEP.offline)));
    if (answer.preview) pic.append(el("span", "chip", "Preview"));
  }

  const size = new ResizeObserver(() => { if (pic) paint(message.answer); });
  const show = (msg) => { message = msg; draw(); };
  ctx.onSky(show);
  ctx.onLookChange(() => { if (pic) paint(message.answer); });
  show({ answer: { mode: "weather", status: "loading" }, events: [], eventsRanOut: false }); // until the host answers
  ctx.requestSky();
}

function evening(d) {
  const title = el("div", "title", "Stargazing tonight");
  if (d.preview) title.append(el("span", "chip", "Preview"));
  if (PLAIN[d.status]) {
    const [head, text] = PLAIN[d.status];
    return [title, el("div", "verdict", head), el("div", "sub", text)];
  }

  if (d.status === "no") {
    const reasons = d.issues.map((i) => ISSUES[i]?.(d)).filter(Boolean);
    return [title, el("div", "verdict no", "Not tonight"), el("div", "spot", reasons.slice(0, 2).join(" · ")), foot(d)];
  }

  const about = d.estimated ? "about " : "";
  const facts = el("div", "facts");
  facts.append(
    fact("Drive there", about + duration(d.driveMinutes)),
    fact(`Round trip, ${d.gazeMinutes} min of stars`, about + duration(d.roundTripMinutes)),
    fact(d.leaveNow ? `Leave now (${clock(d.leaveAt)}), home by` : `Leave at ${clock(d.leaveAt)}, home by`, clock(d.homeAt)),
  );
  return [title, el("div", "verdict yes", d.leaveNow ? "Yes, go tonight" : `Yes, leave at ${clock(d.leaveAt)}`),
    el("div", "spot", d.spot), facts, foot(d)];
}

/** Meteor showers and other events of the next week (the host's list, SkyEvents.cs). */
function eventStrip(events, ranOut) {
  if (ranOut) return [el("div", "event sub", "The sky events list needs next year's dates.")];
  return events.map((e) => {
    const row = el("div", "event");
    const head = el("div", "event-head");
    head.append(el("span", "event-name", e.name), el("span", "when", when(e)));
    row.append(head, el("div", "event-detail", e.detail));
    return row;
  });
}

function when(e) {
  if (e.daysLeft === 0) return "Tonight";
  if (e.daysLeft === 1) return "Tomorrow night";
  const [y, m, d] = e.night.split("-").map(Number);
  return new Date(y, m - 1, d).toLocaleDateString(undefined, { weekday: "short", month: "short", day: "numeric" });
}

/** Cloud, moon and the forecast's own time: an older forecast shows as what it is. */
function foot(d) {
  const moon = d.moonUp ? `moon ${d.moonLit}% lit` : "no moon";
  const cloud = d.cloud == null ? "" : `${d.cloud}% cloud · `;
  return el("div", "foot", `${cloud}${moon} · Open-Meteo, ${clock(d.forecastAt)}`);
}

function fact(label, value) {
  const row = el("div", "fact");
  row.append(el("span", "label", label), el("span", "num", value));
  return row;
}

function duration(minutes) {
  const h = Math.floor(minutes / 60), m = minutes % 60;
  return h ? `${h} h ${String(m).padStart(2, "0")}` : `${m} min`;
}

function clock(ms) {
  return new Date(ms).toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" });
}

function el(tag, cls, text) {
  const e = document.createElement(tag);
  e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}
