// Smart Academic Advisor · Parcial 4 — movimiento y detalles (JS puro, sin dependencias).
(function () {
  'use strict';
  var d = document, reducido = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  var $ = function (s, r) { return (r || d).querySelector(s); };
  var $$ = function (s, r) { return Array.prototype.slice.call((r || d).querySelectorAll(s)); };

  // --- interruptor de animaciones (se recuerda por navegador) ---
  var sw = $('#sw-anim');
  try { if (localStorage.getItem('sa-anim') === '0') { d.documentElement.classList.add('sin-anim'); if (sw) sw.checked = false; } } catch (e) {}
  if (sw) sw.addEventListener('change', function () {
    d.documentElement.classList.toggle('sin-anim', !sw.checked);
    try { localStorage.setItem('sa-anim', sw.checked ? '1' : '0'); } catch (e) {}
  });

  // --- pastilla deslizante del dock ---
  var dock = $('.dock');
  if (dock) {
    var pil = $('.pastilla', dock), links = $$('a:not(.mas)', dock);
    var mover = function (a) {
      if (!a) { pil.style.opacity = 0; return; }
      pil.style.opacity = 1; pil.style.left = a.offsetLeft + 'px'; pil.style.width = a.offsetWidth + 'px';
    };
    var activo = links.filter(function (a) { return a.classList.contains('activo'); })[0];
    mover(activo);
    links.forEach(function (a) {
      a.addEventListener('mouseenter', function () { mover(a); });
      a.addEventListener('focus', function () { mover(a); });
    });
    dock.addEventListener('mouseleave', function () { mover(activo); });
    window.addEventListener('resize', function () { mover(activo); });
  }

  // --- atajo Ctrl+K para la consola del experto ---
  d.addEventListener('keydown', function (e) {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); var i = $('.consulta input'); if (i) { i.focus(); i.select(); } }
  });

  // --- foco de luz que sigue al puntero en las tarjetas ---
  d.addEventListener('pointermove', function (e) {
    var t = e.target.closest && e.target.closest('.tarjeta');
    if (!t) return;
    var r = t.getBoundingClientRect();
    t.style.setProperty('--mx', (e.clientX - r.left) + 'px');
    t.style.setProperty('--my', (e.clientY - r.top) + 'px');
  }, { passive: true });

  // --- números que cuentan hasta su valor ---
  function contar(el) {
    var txt = el.textContent.trim(), m = txt.match(/^(-?\d+(?:[.,]\d+)?)(.*)$/);
    if (!m || reducido || d.documentElement.classList.contains('sin-anim')) return;
    var fin = parseFloat(m[1].replace(',', '.')), dec = (m[1].split(/[.,]/)[1] || '').length, suf = m[2], sep = m[1].indexOf(',') >= 0 ? ',' : '.';
    var t0 = null, dur = 1100;
    function paso(t) {
      if (t0 === null) t0 = t;
      var p = Math.min((t - t0) / dur, 1), k = 1 - Math.pow(1 - p, 4);
      el.textContent = (fin * k).toFixed(dec).replace('.', sep) + suf;
      if (p < 1) requestAnimationFrame(paso);
    }
    el.textContent = (0).toFixed(dec).replace('.', sep) + suf;
    requestAnimationFrame(paso);
  }
  $$('.kpi b, .grande-num, .hero-panel .grande, .anillo .centro b, .metricas b').forEach(contar);

  // --- aparición al hacer scroll ---
  if ('IntersectionObserver' in window && !reducido) {
    var io = new IntersectionObserver(function (es) {
      es.forEach(function (x) { if (x.isIntersecting) { x.target.classList.add('visto'); io.unobserve(x.target); } });
    }, { threshold: .08 });
    $$('.revelar').forEach(function (n) { io.observe(n); });
  } else { $$('.revelar').forEach(function (n) { n.classList.add('visto'); }); }

  // --- árbol de inferencia: abrir / cerrar nodos ---
  $$('.arbol li').forEach(function (li) {
    var b = $('.nodo[data-abre]', li);
    if (b && li.parentNode.classList.contains('arbol') ) li.classList.add('abierto');
    if (b) b.addEventListener('click', function () { li.classList.toggle('abierto'); });
  });
  $$('[data-expandir]').forEach(function (b) {
    b.addEventListener('click', function () {
      var abrir = b.getAttribute('data-expandir') === '1', raiz = d.getElementById(b.getAttribute('data-destino'));
      if (raiz) $$('li', raiz).forEach(function (li) { if ($('.pliega', li)) li.classList.toggle('abierto', abrir); });
    });
  });

  // --- consola lógica: ejemplos que rellenan la caja ---
  $$('.ej').forEach(function (c) {
    c.addEventListener('click', function () { var i = $('.consola-caja input'); if (i) { i.value = c.getAttribute('data-q'); i.form.submit(); } });
  });

  // --- reproductor del dashboard: recorre los alumnos ---
  var rep = $('[data-reproductor]');
  if (rep) {
    var datos = JSON.parse(rep.getAttribute('data-reproductor')), i = 0, tim = null;
    var nom = $('[data-r-nombre]', rep), sub = $('[data-r-sub]', rep), por = $('.portada', rep), bar = $('.progreso i', rep), esp = $('[data-r-esp]', rep);
    function ver(n) {
      i = (n + datos.length) % datos.length; var a = datos[i];
      por.style.transform = 'scale(.9) rotate(-4deg)';
      setTimeout(function () { por.style.transform = ''; }, 120);
      por.firstChild.textContent = a.i; por.setAttribute('data-etq', a.e);
      nom.textContent = a.n; sub.textContent = a.s; esp.textContent = a.r; bar.style.width = a.p + '%';
    }
    $('[data-sig]', rep).addEventListener('click', function () { ver(i + 1); });
    $('[data-ant]', rep).addEventListener('click', function () { ver(i - 1); });
    var pp = $('[data-play]', rep);
    pp.addEventListener('click', function () {
      if (tim) { clearInterval(tim); tim = null; pp.setAttribute('aria-pressed', 'false'); return; }
      pp.setAttribute('aria-pressed', 'true'); tim = setInterval(function () { ver(i + 1); }, 2600);
    });
    ver(0);
  }

  // --- fallback de transición entre secciones (navegadores sin View Transitions) ---
  if (!('CSSViewTransitionRule' in window) && !reducido) {
    d.addEventListener('click', function (e) {
      var a = e.target.closest && e.target.closest('.riel a[href], .dock a[href]');
      if (!a || e.metaKey || e.ctrlKey || e.shiftKey || a.target === '_blank' || a.classList.contains('activo')) return;
      e.preventDefault();
      var c = $('.contenido'); if (c) c.classList.add('saliendo');
      setTimeout(function () { window.location.href = a.getAttribute('href'); }, 230);
    });
  }
})();
