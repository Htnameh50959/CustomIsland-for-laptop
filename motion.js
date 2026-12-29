// How the island moves: a spring from where it is, at the speed it already has, so
// something new in the middle of a movement bends it instead of stopping it.
// Growing overshoots a little; shrinking settles without swinging past.
// The Windows version has the same sums in windows/src/Island.Core/Rules.cs.

// Place and speed at time t (0 → 1, the length of the animation; the speed is per that length).
export function springAt(from, speed, to, t, bounce) {
    if (t >= 1)
        return [to, 0];
    const away = from - to;
    if (bounce) {
        const [damp, turn] = [6.5, 2.4 * Math.PI];
        const side = (speed + damp * away) / turn;
        const [c, s, e] = [Math.cos(turn * t), Math.sin(turn * t), Math.exp(-damp * t)];
        return [to + e * (away * c + side * s),
            e * (turn * (side * c - away * s) - damp * (away * c + side * s))];
    }
    const damp = 9;
    const push = speed + damp * away;
    const e = Math.exp(-damp * t);
    return [to + (away + push * t) * e, e * (push - damp * (away + push * t))];
}

// 62000000 → "62 MB"
export function fmtSize(bytes) {
    const units = ['B', 'kB', 'MB', 'GB', 'TB'];
    let i = 0;
    for (; bytes >= 999.5 && i < units.length - 1; i++)
        bytes /= 1000;
    return `${i > 1 && bytes < 9.95 ? bytes.toFixed(1) : Math.round(bytes)} ${units[i]}`;
}

// seconds → "12 s left"
export function fmtLeft(s) {
    if (!Number.isFinite(s) || s < 0)
        return '';
    if (s < 60)
        return `${Math.max(1, Math.round(s))} s left`;
    const min = Math.round(s / 60);
    return min < 60 ? `${min} min left` : `${Math.floor(min / 60)} h ${min % 60} min left`;
}
