// uPlot charts of the telemetry view. All charts share the distance axis: the cursor and the zoom are synchronised
// (cursor.sync with one key); the mouse wheel zooms around the pointer, reset() shows the whole lap again.
// Called from LapCharts.razor.
window.pitchiefCharts = (function () {
    'use strict';

    const SYNC_KEY = 'pitchief-laps';
    const ZOOM_STEP = 0.8;   // one wheel notch shows 80 % of the current range
    const MIN_SPAN = 20;     // metres: do not zoom in further than this
    const charts = new Map(); // element id -> { plot, observer, fullMin, fullMax }

    function setAll(min, max) {
        charts.forEach(function (other) { other.plot.setScale('x', { min: min, max: max }); });
    }

    // Zooms every chart around the distance under the pointer, kept inside the lap.
    function onWheel(entry, e) {
        e.preventDefault();
        const plot = entry.plot;
        const min = plot.scales.x.min;
        const max = plot.scales.x.max;
        if (min == null || max == null) return;

        const full = entry.fullMax - entry.fullMin;
        const rect = plot.over.getBoundingClientRect();
        const ratio = Math.min(Math.max((e.clientX - rect.left) / rect.width, 0), 1);
        const anchor = min + ratio * (max - min);
        let span = (max - min) * (e.deltaY < 0 ? ZOOM_STEP : 1 / ZOOM_STEP);
        span = Math.min(Math.max(span, Math.min(MIN_SPAN, full)), full);

        let newMin = anchor - ratio * span;
        newMin = Math.min(Math.max(newMin, entry.fullMin), entry.fullMax - span);
        setAll(newMin, newMin + span);
    }

    // Shows the whole lap on every chart.
    function reset(elementId) {
        const entry = charts.get(elementId);
        if (entry) setAll(entry.fullMin, entry.fullMax);
    }

    function destroy(elementId) {
        const entry = charts.get(elementId);
        if (!entry) return;
        charts.delete(elementId);
        try { entry.observer.disconnect(); } catch (e) { /* ignore */ }
        try { entry.plot.destroy(); } catch (e) { /* ignore */ }
    }

    // Shows the distance range [from, to] on every chart (kept inside the lap); null shows the whole lap.
    function setRange(elementId, from, to) {
        const entry = charts.get(elementId);
        if (!entry) return;
        if (from == null || to == null) { setAll(entry.fullMin, entry.fullMax); return; }
        setAll(Math.max(from, entry.fullMin), Math.min(to, entry.fullMax));
    }

    // data: { x: number[], series: (number|null)[][] }
    // options: { title, xLabel, height, range: [min, max] | null, series: [{ label, color, width, dash }] }
    // dotnetRef (optional): told the cursor's distance (OnChartCursor), at most every 50 ms.
    function render(elementId, data, options, dotnetRef) {
        destroy(elementId);
        const element = document.getElementById(elementId);
        if (!element || typeof uPlot === 'undefined' || !data || !data.x || data.x.length === 0) return;
        options = options || {};

        const axis = {
            stroke: 'rgba(244,246,251,0.62)',
            grid: { stroke: 'rgba(255,255,255,0.07)', width: 1 },
            ticks: { stroke: 'rgba(255,255,255,0.12)', width: 1 },
            font: '11px system-ui, sans-serif',
        };

        const series = [{ label: options.xLabel || 'm' }].concat((options.series || []).map(function (s) {
            return {
                label: s.label,
                stroke: s.color,
                width: s.width || 1.6,
                dash: s.dash || undefined,
                points: { show: false },
                spanGaps: false,
            };
        }));

        const yScale = { auto: true };
        if (options.range) yScale.range = function () { return options.range; };

        const plot = new uPlot({
            width: Math.max(element.clientWidth, 200),
            height: options.height || 170,
            title: options.title,
            series: series,
            scales: { x: { time: false }, y: yScale },
            axes: [Object.assign({}, axis), Object.assign({}, axis, { size: 56 })],
            cursor: {
                sync: { key: SYNC_KEY, scales: ['x', null] },
                // No drag selection: zooming is done with the wheel and undone with the RESET button.
                drag: { x: false, y: false, setScale: false },
            },
            legend: { live: true },
            hooks: dotnetRef ? { setCursor: [function (u) { reportCursor(dotnetRef, data.x, u.cursor.idx); }] } : {},
        }, [data.x].concat(data.series), element);

        const entry = { plot: plot, observer: null, fullMin: data.x[0], fullMax: data.x[data.x.length - 1] };
        plot.over.addEventListener('wheel', function (e) { onWheel(entry, e); }, { passive: false });
        // uPlot resets the scale on a double click; the RESET button does that now.
        plot.over.addEventListener('dblclick', function (e) { e.stopPropagation(); }, true);

        const observer = new ResizeObserver(function () {
            const width = Math.max(element.clientWidth, 200);
            if (width !== plot.width) plot.setSize({ width: width, height: plot.height });
        });
        observer.observe(element);
        entry.observer = observer;
        charts.set(elementId, entry);
    }

    let lastReport = 0;
    let lastIdx = -1;
    function reportCursor(dotnetRef, xs, idx) {
        if (idx == null || idx < 0 || idx >= xs.length || idx === lastIdx) return;
        lastIdx = idx;
        const now = Date.now();
        if (now - lastReport < 50) return;
        lastReport = now;
        dotnetRef.invokeMethodAsync('OnChartCursor', xs[idx]).catch(function () { /* page gone */ });
    }

    // Puts the cursor on `distance` (metres) on every chart; a zoomed chart is scrolled so the point is visible.
    // Each plot is set explicitly: uPlot's setCursor publishes to the sync group only with its private _pub flag.
    function setCursor(elementId, distance) {
        const entry = charts.get(elementId);
        if (!entry || !Number.isFinite(distance)) return;
        const plot = entry.plot;
        const scale = plot.scales.x;
        if (scale.min != null && scale.max != null && (distance < scale.min || distance > scale.max)) {
            const half = (scale.max - scale.min) / 2;
            setAll(distance - half, distance + half);
        }

        charts.forEach(function (other) {
            const p = other.plot;
            p.setCursor({ left: p.valToPos(distance, 'x'), top: p.over.clientHeight / 2 });
        });
    }

    return { render: render, setCursor: setCursor, setRange: setRange, reset: reset, destroy: destroy };
})();
