/* 263: ranking de mascotas y cazadores, debajo del ranking */
(() => {
  const el = (t, p = {}, ...h) => {
    const n = document.createElement(t);
    for (const [k, v] of Object.entries(p)) {
      if (k === "class") n.className = v; else if (k === "text") n.textContent = v; else if (k === "html") n.innerHTML = v; else n.setAttribute(k, v);
    }
    h.flat().filter(Boolean).forEach(x => n.append(x));
    return n;
  };
  const cara = n => window.App && App.imgSkin ? App.imgSkin(n, { tipo: "cara", clase: "cz-cara", tam: 64 })
    : el("img", { class: "cz-cara", src: `https://mc-heads.net/avatar/${encodeURIComponent(n)}/64`, alt: "" });
  const MED = ["🥇", "🥈", "🥉"];

  function tabla(titulo, icono, sub, filas, valor, extra, max) {
    const lista = filas.slice(0, 8);
    const top = Math.max(1, ...lista.map(valor));
    return el("article", { class: "cz-card" },
      el("div", { class: "cz-cabeza" }, el("span", { class: "cz-ico", text: icono }),
        el("div", {}, el("h3", { text: titulo }), el("p", { text: sub }))),
      lista.length ? el("ol", { class: "cz-lista" }, lista.map((j, k) =>
        el("li", { class: "cz-fila" + (k === 0 ? " mvp" : "") },
          el("span", { class: "cz-pos", text: MED[k] || String(k + 1) }), cara(j.nombre),
          el("span", { class: "cz-info" }, el("b", { text: j.nombre }), el("small", { text: extra(j) }),
            el("span", { class: "cz-barra" }, el("i", { style: `width:${Math.max(5, valor(j) * 100 / (max || top))}%` }))),
          el("span", { class: "cz-val", text: String(valor(j)) }))))
        : el("p", { class: "cz-vacio", text: "Nadie todavía. ¡Sé el primero!" }));
  }

  async function pintar() {
    for (let k = 0; k < 50 && !(window.App && App.imgSkin); k++) await new Promise(r => setTimeout(r, 100));
    const caja = document.getElementById("ranking-caja");
    if (!caja) return;
    let d;
    try { d = await (await fetch("data.json?v=" + Date.now(), { cache: "no-store" })).json(); } catch { return; }
    const js = d.jugadores || [];
    const masc = js.filter(j => (j.mascota || 0) > 0).sort((a, b) => b.mascota - a.mascota);
    const caz = js.filter(j => (j.bestiario || 0) > 0).sort((a, b) => b.bestiario - a.bestiario || (b.cazador || 0) - (a.cazador || 0));
    document.getElementById("cz-caja")?.remove();
    caja.after(el("div", { id: "cz-caja", class: "cz-caja" },
      tabla("Mejores mascotas", "🐾", "El nivel de su mascota más fuerte", masc, j => j.mascota, () => "Nivel de mascota"),
      tabla("Cazadores", "🏹", "Monstruos descubiertos en el bestiario", caz, j => j.bestiario, j => `Cazador nivel ${j.cazador || 0} · de 65`, 65)));
  }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", pintar); else pintar();
  setInterval(pintar, 5 * 60 * 1000);
})();
