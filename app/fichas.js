/* 98: la ficha de cada pelea. El bot sube fichas.json despues de cada jefe. */
(() => {
  const $ = s => document.querySelector(s);
  const el = (t, p = {}, ...h) => {
    const n = document.createElement(t);
    for (const [k, v] of Object.entries(p)) {
      if (k === "class") n.className = v;
      else if (k === "html") n.innerHTML = v;
      else if (k === "text") n.textContent = v;
      else n.setAttribute(k, v);
    }
    h.flat().filter(Boolean).forEach(x => n.append(x));
    return n;
  };
  const cara = (n, clase) => {
    if (window.App && App.imgSkin) return App.imgSkin(n, { tipo: "cara", clase, tam: 64 });
    return el("img", { class: clase, src: `https://mc-heads.net/avatar/${encodeURIComponent(n)}/64`, alt: "" });
  };
  const MEDALLA = ["🥇", "🥈", "🥉"];

  async function traer() {
    try {
      const r = await fetch("fichas.json?v=" + Date.now(), { cache: "no-store" });
      return r.ok ? await r.json() : [];
    } catch { return []; }
  }

  function tarjeta(f, jefe, i) {
    const lista = f.Dano || f.dano || [];
    const total = lista.reduce((a, b) => a + (b.Dano || b.dano || 0), 0);
    const top = lista[0] ? (lista[0].Dano || lista[0].dano || 0) : 1;
    const filas = lista.slice(0, 8).map((l, k) => {
      const nombre = l.Jugador || l.jugador, d = l.Dano || l.dano || 0;
      const pct = total > 0 ? Math.round(d * 100 / total) : 0;
      return el("li", { class: "fp-fila" + (k === 0 ? " mvp" : "") },
        el("span", { class: "fp-pos", text: MEDALLA[k] || String(k + 1) }),
        cara(nombre, "fp-cara"),
        el("span", { class: "fp-info" },
          el("b", { text: nombre }),
          el("span", { class: "fp-barra" }, el("i", { style: `width:${Math.max(4, d * 100 / Math.max(1, top))}%` }))),
        el("span", { class: "fp-dano", html: `${d}<small>${pct}%</small>` }));
    });
    const fecha = f.Fecha || f.fecha;
    const min = f.Minutos ?? f.minutos ?? 0, sg = f.Segundos ?? f.segundos ?? 0;
    const a = el("article", { class: "poster ficha-p" },
      el("span", { class: "sello verde", text: "VENCIDO" }),
      el("span", { class: "p-num", text: String(i + 1).padStart(2, "0") + "/08" }),
      el("div", { class: "p-txt" },
        el("p", { class: "lema", text: `Duró ${min} min ${sg} s · pelearon ${lista.length}` }),
        el("h3", { text: f.Nombre || f.nombre || (jefe && jefe.n) || "" }),
        el("div", { class: "p-pie" },
          el("span", { text: fecha ? new Date(fecha).toLocaleDateString("es-MX", { weekday: "short", day: "numeric", month: "short" }).replace(/\./g, "").toUpperCase() : "" }),
          el("span", { text: `${total} DE DAÑO` })),
        filas.length ? el("ol", { class: "fp-lista" }, filas) : el("p", { class: "fp-vacia", text: "Nadie le alcanzó a pegar." })));
    if (jefe && window.JefeArte) { a.style.background = JefeArte.fondo(jefe); a.prepend(JefeArte.escena(jefe, 130)); }
    else a.prepend(el("img", { class: "fp-cartel", src: `img/jefes/${f.Jefe || f.jefe}.png`, alt: "" }));
    return a;
  }

  async function pintar() {
    for (let k = 0; k < 50 && !(window.App && App.imgSkin && window.JefeArte); k++) await new Promise(r => setTimeout(r, 100));
    const fichas = await traer();
    if (!Array.isArray(fichas) || fichas.length === 0) return;
    const caja = $("#fichas-caja");
    if (!caja) return;
    const orden = (window.JEFES || []).map(j => j.id);
    fichas.sort((a, b) => orden.indexOf(a.Jefe || a.jefe) - orden.indexOf(b.Jefe || b.jefe));
    caja.innerHTML = "";
    fichas.forEach(f => {
      const id = f.Jefe || f.jefe;
      caja.append(tarjeta(f, (window.JEFES || []).find(j => j.id === id), Math.max(0, orden.indexOf(id))));
    });
    const sec = $("#fichas");
    if (sec) sec.hidden = false;
  }

  if (document.readyState === "loading") addEventListener("DOMContentLoaded", pintar);
  else pintar();
})();
