// The server settles a whole shift at once. Show three sample visits during that shift.
function animateCustomers(layer, duration, initialDeadline) {
    if (!layer) return null;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    const actors = Array.from(layer.querySelectorAll('.customer'), node => ({
        node, initial: node.getAttribute('transform'),
        legs: Array.from(node.querySelectorAll('.leg'), leg => leg.children),
        torso: node.querySelector('.torso'), face: node.querySelector('.face'),
        arm: node.querySelector('.arm'), sleeve: node.querySelector('.sleeve'),
        far: node.querySelector('.far-arm'), item: node.querySelector('.purchase'),
        shine: node.querySelector('.shine'), carried: null
    }));
    const windows = document.querySelectorAll('[data-display-x]');
    let purchases = layer.dataset.purchases ? layer.dataset.purchases.split(',').map(Number) : [];
    let end = initialDeadline;
    let frame = 0;
    const move = (node, x, y) => node.setAttribute('transform', `translate(${x} ${y})`);
    const ease = value => {
        const t = Math.max(0, Math.min(1, value));
        return t * t * (3 - 2 * t);
    };

    function pose(actor, t, product) {
        // t is seconds relative to the handoff. Feet stop before the arm reaches out.
        const walking = ease((Math.abs(t) - 0.9) / 0.45);
        const travel = Math.sign(t) * Math.max(0, Math.abs(t) - 0.95) * 100;
        const x = 457 + travel;
        const y = 439 - 25 * (1 - ease(Math.abs(travel) / 140));
        const phase = travel * Math.PI / 34;
        const bob = -3 * Math.sin(phase) ** 2 * walking;
        const swing = 15 * Math.sin(phase) * walking;
        move(actor.node, x, y);
        move(actor.torso, 0, bob);
        actor.legs.forEach(([leg, shoe], i) => {
            const side = i ? 1 : -1;
            const foot = side * (swing + 6 * (1 - walking));
            const height = -4 - 9 * Math.max(0, side * Math.cos(phase)) * walking;
            const knee = foot / 2 + 3 + (-4 - height) * 0.8;
            leg.setAttribute('d', `M${side * 4} ${-35 + bob} L${knee} ${-21 + bob} L${foot} ${height}`);
            move(shoe, foot, height);
        });
        actor.far.setAttribute('d', `M7 ${-60 + bob}l${7 + swing} 26`);

        if (t < -0.8) actor.carried = null;
        if (t >= -0.8 && t <= 0.1) actor.carried = product;
        const display = actor.carried == null ? null : document.getElementById('item-' + actor.carried);
        const reach = display ? ease((t + 0.8) / 0.8) : 0;
        const lower = ease((t - 0.12) / 0.65);
        const palmX = (-7 - swing) * (1 - reach) + (36 - lower * 11) * reach;
        const palmY = bob - 32 - reach * (34 - lower * 24);
        const elbowX = -8 + (palmX + 7) * 0.45;
        const elbowY = bob - 45 - reach * (11 - lower * 8);
        const arm = `M-6 ${-60 + bob} L${elbowX} ${elbowY}`;
        actor.arm.setAttribute('d', arm + ` L${palmX} ${palmY}`);
        actor.sleeve.setAttribute('d', arm);
        actor.face.setAttribute('transform', `rotate(${reach * (lower * 16 - 10)} 0 -74)`);
        actor.item.setAttribute('visibility', display ? 'visible' : 'hidden');
        actor.shine.setAttribute('visibility', display && t > 0 && t < 0.64 ? 'visible' : 'hidden');
        if (!display) return;
        if (t < 0.6) display.parentNode.setAttribute('opacity', ease((t - 0.08) / 0.52));
        const sourceX = Number(display.parentNode.dataset.displayX);
        const pickX = (sourceX - x) * (1 - reach) + (palmX + 6) * reach + 19 * Math.sin(Math.PI * reach);
        const pickY = (312 - y) * (1 - reach) + (palmY - 11) * reach - 30 * Math.sin(Math.PI * reach);
        actor.item.setAttribute('href', '#' + display.id);
        actor.item.setAttribute('transform', `translate(${pickX} ${pickY}) scale(${1 - reach * .25})`);
        move(actor.shine, pickX + 22, pickY - 22 - 25 * t);
        actor.shine.setAttribute('opacity', 1 - ease(t / .64));
    }

    function draw(now) {
        frame = 0;
        if (document.hidden || end === null || reduced.matches) return;
        windows.forEach(slot => slot.removeAttribute('opacity'));
        const elapsed = duration - Math.max(0, end - now) / 1000;
        actors.forEach((actor, index) => {
            const fraction = (index + .5) / actors.length;
            let t = elapsed - fraction * duration;
            if (t > duration / 2) t -= duration;
            if (t < -duration / 2) t += duration;
            const product = index < purchases.length
                ? purchases[Math.floor(fraction * purchases.length)] : null;
            pose(actor, t, product);
        });
        if (now < end) frame = requestAnimationFrame(draw);
    }

    function refresh() {
        if (frame) cancelAnimationFrame(frame);
        if (end === null || reduced.matches) {
            windows.forEach(slot => slot.removeAttribute('opacity'));
            for (const actor of actors) {
                pose(actor, -1, null);
                actor.node.setAttribute('transform', actor.initial);
            }
        } else draw(performance.now());
    }
    reduced.addEventListener('change', refresh);
    document.addEventListener('visibilitychange', refresh);
    refresh();
    return (nextEnd, items) => {
        end = nextEnd;
        purchases = items;
        refresh();
    };
}
