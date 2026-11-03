// Keeps the player's row (tr.me) visible inside a scrolling table container without scrolling the page itself.
window.pitchiefField = (function () {
    function keepInView(containerId) {
        const box = document.getElementById(containerId);
        const row = box && box.querySelector('tr.me');
        if (!row) return;
        const top = row.offsetTop - box.clientHeight / 2 + row.offsetHeight / 2;
        box.scrollTop = Math.max(0, top);
    }

    return { keepInView: keepInView };
})();
