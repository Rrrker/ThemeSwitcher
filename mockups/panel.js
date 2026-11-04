/* Theme Switcher — 浮层行为
   深色 / 浅色两屏共用。弧线两端可拖、刻度与区间同源、状态文字实时跟随。 */

(function () {
  'use strict';

  var root = document.documentElement;

  // 弧线的三次贝塞尔控制点（SVG 用户坐标）
  var P = [[10, 78], [92, 38], [240, 38], [322, 78]];
  var VB = { x: -2, y: 30, w: 336, h: 70 };
  var SNAP = 15;              // 吸附到 15 分钟
  var MIN_GAP = 60;           // 浅色时段至少 1 小时
  var NOW = 22 * 60 + 14;     // 演示用固定“现在”，实际由系统时间填充

  var svg   = document.getElementById('arcSvg');
  var wrap  = document.getElementById('arcWrap');
  var track = document.getElementById('trackPath');
  var band  = document.getElementById('bandPath');
  var tickG = document.getElementById('tickGroup');
  var tickL = document.getElementById('tickLabels');
  var hs    = document.getElementById('handleStart');
  var he    = document.getElementById('handleEnd');
  var tip   = document.getElementById('dragTip');
  var badge = document.getElementById('stateBadge');
  var sub   = document.getElementById('stateSub');
  var next  = document.getElementById('nextSwitch');
  var icon  = document.getElementById('brandUse');

  if (!svg) return;

  var start = 8 * 60;    // 浅色时段开始
  var end   = 18 * 60;   // 浅色时段结束

  // ---- 曲线 ----
  function pt(t) {
    var u = 1 - t;
    var a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
    return {
      x: a * P[0][0] + b * P[1][0] + c * P[2][0] + d * P[3][0],
      y: a * P[0][1] + b * P[1][1] + c * P[2][1] + d * P[3][1]
    };
  }

  function subPath(t0, t1, steps) {
    var d = '';
    for (var i = 0; i <= steps; i++) {
      var t = t0 + (t1 - t0) * i / steps;
      var p = pt(t);
      d += (i ? ' L' : 'M') + p.x.toFixed(1) + ',' + p.y.toFixed(1);
    }
    return d;
  }

  function nearestT(p) {
    var best = 0, bestD = Infinity;
    for (var i = 0; i <= 400; i++) {
      var t = i / 400, q = pt(t);
      var dx = q.x - p.x, dy = q.y - p.y;
      var d = dx * dx + dy * dy;
      if (d < bestD) { bestD = d; best = t; }
    }
    return best;
  }

  // ---- 时间 ----
  function fmt(min) {
    min = ((min % 1440) + 1440) % 1440;
    var h = Math.floor(min / 60), m = min % 60;
    return (h < 10 ? '0' : '') + h + ':' + (m < 10 ? '0' : '') + m;
  }
  function inLight(min) { return min >= start && min < end; }

  // ---- 渲染 ----
  function render() {
    track.setAttribute('d', subPath(0, 1, 80));
    band.setAttribute('d', subPath(start / 1440, end / 1440, 48));

    var ps = pt(start / 1440), pe = pt(end / 1440);
    hs.setAttribute('transform', 'translate(' + ps.x.toFixed(1) + ',' + ps.y.toFixed(1) + ')');
    he.setAttribute('transform', 'translate(' + pe.x.toFixed(1) + ',' + pe.y.toFixed(1) + ')');
    hs.setAttribute('aria-valuenow', start);
    hs.setAttribute('aria-valuetext', fmt(start));
    he.setAttribute('aria-valuenow', end);
    he.setAttribute('aria-valuetext', fmt(end));

    var light = inLight(NOW);
    var lastSwitch = light ? start : end;
    var nextSwitch = light ? end : start;
    var since = NOW - lastSwitch;
    if (since < 0) since += 1440;
    var hh = Math.floor(since / 60), mm = since % 60;

    badge.textContent = light ? '浅色' : '深色';
    badge.classList.toggle('is-light', light);
    sub.textContent = '已持续 ' + (hh > 0 ? hh + ' 小时 ' : '') + mm + ' 分';
    next.textContent = fmt(nextSwitch);

    // 标题图标跟着当前主题走
    if (icon) icon.setAttribute('href', light ? '#i-sun' : '#i-moon');

    svg.setAttribute('aria-label',
      '24 小时时段示意：' + fmt(start) + ' 至 ' + fmt(end) + ' 为浅色时段');
  }

  // ---- 刻度（与曲线同源） ----
  (function buildTicks() {
    var NS = 'http://www.w3.org/2000/svg';
    [0, 6, 12, 18, 24].forEach(function (h) {
      var t = h / 24, p = pt(t);
      var line = document.createElementNS(NS, 'line');
      line.setAttribute('x1', p.x.toFixed(1));
      line.setAttribute('x2', p.x.toFixed(1));
      line.setAttribute('y1', (p.y - 6.5).toFixed(1));
      line.setAttribute('y2', (p.y + 8.5).toFixed(1));
      tickG.appendChild(line);

      var txt = document.createElementNS(NS, 'text');
      txt.setAttribute('x', p.x.toFixed(1));
      txt.setAttribute('y', (p.y + 24).toFixed(1));
      txt.textContent = (h < 10 ? '0' : '') + h;
      tickL.appendChild(txt);
    });
  })();

  // ---- 拖动 ----
  function svgPoint(evt) {
    var r = svg.getBoundingClientRect();
    return {
      x: VB.x + (evt.clientX - r.left) / r.width  * VB.w,
      y: VB.y + (evt.clientY - r.top)  / r.height * VB.h
    };
  }

  function placeTip(min, t) {
    var p = pt(t);
    var sr = svg.getBoundingClientRect();
    var wr = wrap.getBoundingClientRect();
    tip.style.left = ((p.x - VB.x) / VB.w * sr.width + (sr.left - wr.left)) + 'px';
    tip.style.top  = ((p.y - VB.y) / VB.h * sr.height + (sr.top - wr.top) - 10) + 'px';
    tip.textContent = fmt(min);
  }

  function beginDrag(which, evt) {
    evt.preventDefault();
    var el = which === 'start' ? hs : he;
    el.classList.add('is-dragging');
    el.focus({ preventScroll: true });
    tip.hidden = false;

    function move(e) {
      var p = svgPoint(e);
      var snapped = Math.round(nearestT(p) * 1440 / SNAP) * SNAP;

      if (which === 'start') {
        start = Math.max(0, Math.min(snapped, end - MIN_GAP));
        start = Math.min(start, 1440 - MIN_GAP);
        placeTip(start, start / 1440);
      } else {
        end = Math.min(1440, Math.max(snapped, start + MIN_GAP));
        end = Math.max(end, MIN_GAP);
        placeTip(end, end / 1440);
      }
      render();
    }

    function up() {
      el.classList.remove('is-dragging');
      tip.hidden = true;
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
    }

    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
    move(evt);
  }

  hs.addEventListener('pointerdown', function (e) { beginDrag('start', e); });
  he.addEventListener('pointerdown', function (e) { beginDrag('end', e); });

  // 键盘：方向键 ±15 分钟，Shift ±60
  function keyHandler(which) {
    return function (e) {
      var step = e.shiftKey ? 60 : SNAP;
      var delta = 0;
      if (e.key === 'ArrowLeft' || e.key === 'ArrowDown') delta = -step;
      else if (e.key === 'ArrowRight' || e.key === 'ArrowUp') delta = step;
      else return;
      e.preventDefault();

      if (which === 'start') {
        start = Math.max(0, Math.min(start + delta, end - MIN_GAP));
      } else {
        end = Math.min(1440, Math.max(end + delta, start + MIN_GAP));
      }
      tip.hidden = true;
      render();
    };
  }
  hs.addEventListener('keydown', keyHandler('start'));
  he.addEventListener('keydown', keyHandler('end'));

  render();
})();
