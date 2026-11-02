// uPlot charts of the telemetry view. All charts share the distance axis: the cursor and the zoom are synchronised
// (cursor.sync with one key); a selection zooms, a double click resets. Called from LapCharts.razor.
window.pitchiefCharts = (function () {
    'use strict';

    const SYNC_KEY = 'pitchief-laps';
    const charts = new Map(); // element id -> { plot, observer }

    function destroy(elementId) {
        const entry = charts.get(elementId);
        if (!entry) return;
        charts.delete(elementId);
        try { entry.observer.disconnect(); } catch (e) { /* ignore */ }
        try { entry.plot.destroy(); } catch (e) { /* ignore */ }
    }

    // data: { x: number[], series: (number|null)[][] }
    // options: { title, xLabel, height, range: [min, max] | null, series: [{ label, color, width, dash }] }
    function render(elementId, data, options) {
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
                drag: { x: true, y: false, setScale: true },
            },
            legend: { live: true },
        }, [data.x].concat(data.series), element);

        // uPlot's own double-click reset does not reliably undo a selection zoom; reset every chart to the whole lap.
        const fullMin = data.x[0];
        const fullMax = data.x[data.x.length - 1];
        plot.over.addEventListener('dblclick', function (e) {
            e.preventDefault();
            e.stopPropagation();
            charts.forEach(function (other) { other.plot.setScale('x', { min: fullMin, max: fullMax }); });
        }, true);

        const observer = new ResizeObserver(function () {
            const width = Math.max(element.clientWidth, 200);
            if (width !== plot.width) plot.setSize({ width: width, height: plot.height });
        });
        observer.observe(element);
        charts.set(elementId, { plot: plot, observer: observer });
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
            charts.forEach(function (other) { other.plot.setScale('x', { min: distance - half, max: distance + half }); });
        }

        charts.forEach(function (other) {
            const p = other.plot;
            p.setCursor({ left: p.valToPos(distance, 'x'), top: p.over.clientHeight / 2 });
        });
    }

    return { render: render, setCursor: setCursor, destroy: destroy };
})();
