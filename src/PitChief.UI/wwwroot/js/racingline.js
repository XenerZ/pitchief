// Racing line map helpers: a pointer position (client pixels) in the map's SVG coordinates (its current viewBox).
window.pitchiefMap = (function () {
    function toSvg(svg, clientX, clientY) {
        if (!svg || !svg.getScreenCTM) return null;
        const ctm = svg.getScreenCTM();
        if (!ctm) return null;
        const p = svg.createSVGPoint();
        p.x = clientX;
        p.y = clientY;
        const q = p.matrixTransform(ctm.inverse());
        return [q.x, q.y];
    }

    return { toSvg: toSvg };
})();
