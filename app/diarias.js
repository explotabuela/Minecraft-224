/* Misiones diarias: quién las lleva perfectas y qué días le faltaron a cada quien */
(function () {
  "use strict";
  const INICIO = new Date("2026-12-18T18:00:00-07:00").getTime();
  const DESDE = 7;      // primer día con registro (antes no se guardaba)
  const ULTIMO = 49;    // último día con diarias
  const DIA = 864e5;
  const MESES = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
  const DIAS = ["dom", "lun", "mar", "mié", "jue", "vie", "sáb"];

  const hoy = () => Math.min(ULTIMO, Math.floor((Date.now() - INICIO) / DIA));
  const fechaDe = d => {
    const f = new Date(INICIO + d * DIA + 1e3);
    return `${DIAS[f.getDay()]} ${f.getDate()} ${MESES[f.getMonth()]}`;
  };

  function estado(j) {
    const m = j.misiones || {}, hechos = new Set(m.dias || []), h = hoy();
    const pasados = [];
    for (let d = DESDE; d < h; d++) pasados.push(d);
    const faltan = pasados.filter(d => !hechos.has(d));
    const completos = [...hechos].filter(d => d >= DESDE && d <= h).length;
    return {
      hechos, faltan, completos, posibles: pasados.length + (hechos.has(h) ? 1 : 0),
      hoyListo: hechos.has(h), perfecto: faltan.length === 0 && completos > 0,
      diarias: m.diarias || 0, semanales: m.semanales || 0, semanas: (m.semanas || []).length,
    };
  }

  function esperar(fn) {
    const ir = () => window.App.listo.then(() => setTimeout(() => fn(window.App), 0));
    if (window.App) ir(); else addEventListener("DOMContentLoaded", ir);
  }

  esperar(App => {
    const { el, esc } = App;
    App.Diarias = { hoy, fechaDe, estado, DESDE };

    // ---------- Pestaña "Misiones" del perfil ----------
    App.vistaMisiones = j => {
      const e = estado(j), h = hoy();
      const celdas = [];
      for (let d = DESDE; d <= h; d++) {
        const ok = e.hechos.has(d), esHoy = d === h;
        celdas.push(el("span", {
          class: "d-celda " + (ok ? "ok" : esHoy ? "hoy" : "no"),
          title: fechaDe(d) + (ok ? " · las 3 hechas" : esHoy ? " · hoy, todavía hay tiempo" : " · le faltó"),
          text: String(new Date(INICIO + d * DIA + 1e3).getDate()),
        }));
      }
      return el("div", { class: "d-perfil" },
        el("div", { class: "perfil-stats" },
          tarjeta("Días con las 3 diarias", `${e.completos}`, `de ${e.posibles || 0} desde el ${fechaDe(DESDE)}`),
          tarjeta("Misiones diarias", `${e.diarias}`, "completadas"),
          tarjeta("Misiones semanales", `${e.semanales}`, `${e.semanas} semana${e.semanas === 1 ? "" : "s"} con las 4`)),
        el("h4", { class: "d-tit", text: e.perfecto ? "⭐ Va perfecto, no le ha faltado ningún día" : "Calendario de diarias" }),
        el("div", { class: "d-cal" }, celdas),
        e.faltan.length ? el("p", { class: "d-faltan", html: `<b>Le faltó:</b> ${e.faltan.map(fechaDe).map(esc).join(", ")}` }) : null,
        el("p", { class: "d-nota", text: e.hoyListo ? "Hoy ya las hizo." : "Las de hoy siguen abiertas hasta las 6 pm." }));
    };
    const tarjeta = (t, v, s) => el("div", { class: "d-tarjeta" }, el("small", { text: t }), el("b", { text: v }), el("span", { text: s }));

    // ---------- Tabla en la sección de misiones ----------
    const caja = document.getElementById("misiones");
    if (!caja) return;
    const lista = App.jugadores
      .map(j => ({ j, e: estado(j) }))
      .filter(x => x.e.completos > 0 || x.e.diarias > 0)
      .sort((a, b) => b.e.completos - a.e.completos || b.e.diarias - a.e.diarias || a.j.nombre.localeCompare(b.j.nombre));
    const h = hoy();
    const bloque = el("div", { class: "d-tabla" },
      el("h3", { text: "Diarias de la temporada" }),
      el("p", { class: "d-sub", text: `Días con las 3 diarias desde el ${fechaDe(DESDE)}. ⭐ = no le ha faltado ninguno. Al final, el que haga más se lleva su premio en los Óscars.` }),
      lista.length
        ? el("ol", { class: "d-filas" }, lista.map(({ j, e }) => el("li", { onclick: () => App.abrirPerfil && App.abrirPerfil(j.nombre) },
            el("span", { class: "d-nom", text: (e.perfecto ? "⭐ " : "") + j.nombre }),
            el("span", { class: "d-num", text: `${e.completos}/${e.posibles}` }),
            el("span", { class: "d-falta", text: e.faltan.length ? `Le faltó ${e.faltan.length === 1 ? "el " + fechaDe(e.faltan[0]) : e.faltan.length + " días"}` : e.hoyListo ? "Hoy ya" : "Va perfecto" }))))
        : el("p", { class: "d-vacio", text: h < DESDE ? "Empieza a contar el " + fechaDe(DESDE) + "." : "Todavía nadie completa las 3 de un día. ¡Sé el primero!" }));
    (caja.querySelector(".misiones") || caja).after(bloque);
  });
})();
