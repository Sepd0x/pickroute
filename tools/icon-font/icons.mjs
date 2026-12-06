// Pickroute Icons: the app's own icon font, drawn here. `node tools/icon-font/icons.mjs` writes
// src/Assets/Fonts/PickrouteIcons.ttf (needs the .NET SDK, for WPF's outlines, and Python with fontTools).
// Drawn on a 24 grid with 2 clear at each side; the font's em is the 20 units in between (VB), as Segoe Fluent Icons
// fills its em, so a 22 px icon stays 22 px. One line weight (W), round caps and joins, 2.5 corners on boxes. "line" is
// stroked, "solid" filled: a page's icon has at most one solid part, and only where it is a point (the logo's point, a
// head, the centre of a crosshair). cp is the character the app asks for. Two of Segoe's mean something else here: E710 (Add in
// Segoe) is the Crosshairs page's crosshair and E7C1 (a flag) the Achievements trophy, as the pages had them; Add and the
// player's flag take characters of our own from F8B0.
export const W = 1.7;
// The 24 grid's 2 px clear at each side is left out when drawn: 20 units fill the box (as a font's em).
export const VB = '2 2 20 20';

const C = (cx, cy, r) => `M${cx - r},${cy}a${r},${r} 0 1,0 ${2 * r},0a${r},${r} 0 1,0 ${-2 * r},0Z`;
const RR = (x, y, w, h, r) =>
  `M${x + r},${y}H${x + w - r}A${r},${r} 0 0 1 ${x + w},${y + r}V${y + h - r}A${r},${r} 0 0 1 ${x + w - r},${y + h}` +
  `H${x + r}A${r},${r} 0 0 1 ${x},${y + h - r}V${y + r}A${r},${r} 0 0 1 ${x + r},${y}Z`;
const pt = (cx, cy, r, deg) => [cx + r * Math.cos((deg * Math.PI) / 180), cy + r * Math.sin((deg * Math.PI) / 180)].map(v => +v.toFixed(3));

function star(cx = 12, cy = 12.6, R = 9.3, r = 4.1) {
  const p = [];
  for (let i = 0; i < 10; i++) p.push(pt(cx, cy, i % 2 ? r : R, -90 + i * 36));
  return 'M' + p.map(q => q.join(',')).join('L') + 'Z';
}

function gear(cx = 12, cy = 12, n = 8, R = 9.4, r = 7.2, tip = 7.5, root = 12.5) {
  let d = '';
  for (let i = 0; i < n; i++) {
    const a = (360 / n) * i - 90;
    const p1 = pt(cx, cy, r, a - root), p2 = pt(cx, cy, R, a - tip), p3 = pt(cx, cy, R, a + tip), p4 = pt(cx, cy, r, a + root);
    d += (i ? 'L' : 'M') + p1.join(',') + 'L' + p2.join(',') + 'L' + p3.join(',') + 'L' + p4.join(',');
    const next = pt(cx, cy, r, a + 360 / n - root);
    d += `A${r},${r} 0 0 1 ${next.join(',')}`;
  }
  return d + 'Z';
}

function arc(cx, cy, r, a0, a1) {
  const p0 = pt(cx, cy, r, a0), p1 = pt(cx, cy, r, a1);
  const large = Math.abs(a1 - a0) > 180 ? 1 : 0;
  return `M${p0.join(',')}A${r},${r} 0 ${large},${a1 > a0 ? 1 : 0} ${p1.join(',')}`;
}

// moves a drawing made upright: turns it by deg round (12,12), scales it by k and shifts it (absolute M, L, C only)
function turn(d, deg, k = 1, tx = 0, ty = 0) {
  const a = (deg * Math.PI) / 180, c = Math.cos(a), s = Math.sin(a);
  return d.replace(/(-?[\d.]+),(-?[\d.]+)/g, (_, x, y) => {
    const X = (x - 12) * k, Y = (y - 12) * k;
    return `${+(12 + X * c - Y * s + tx).toFixed(3)},${+(12 + X * s + Y * c + ty).toFixed(3)}`;
  });
}

// an arc that ends in an open arrowhead, going clockwise from a0 to a1
function arrowArc(cx, cy, r, a0, a1, head = 2.6) {
  const t = pt(cx, cy, r, a1), th = (a1 * Math.PI) / 180;
  const dir = [-Math.sin(th), Math.cos(th)], nrm = [Math.cos(th), Math.sin(th)];
  const back = [t[0] - head * dir[0], t[1] - head * dir[1]];
  const w1 = [back[0] + head * nrm[0], back[1] + head * nrm[1]].map(v => +v.toFixed(3));
  const w2 = [back[0] - head * nrm[0], back[1] - head * nrm[1]].map(v => +v.toFixed(3));
  return [arc(cx, cy, r, a0, a1), `M${w1.join(',')}L${t.join(',')}L${w2.join(',')}`];
}

function sector(cx, cy, r, a0, a1) {
  const p0 = pt(cx, cy, r, a0), p1 = pt(cx, cy, r, a1);
  return `M${cx},${cy}L${p0.join(',')}A${r},${r} 0 0,1 ${p1.join(',')}Z`;
}

export const ICONS = [
  // ---- Sidebar: pages
  { id: 'connection', cp: 'EA18', group: 'page', name: 'Connection (a route ending at the point, in the shield)', line: ['M12,3.2L19,5.7V11.2C19,15.6 16.1,19.1 12,20.8C7.9,19.1 5,15.6 5,11.2V5.7Z', 'M8.7,16.2C9.3,13.9 10.4,12.5 11.9,11.6'], solid: [C(14.1, 9.7, 1.9)] },
  { id: 'servers', cp: 'E968', group: 'page', name: 'Servers', line: [RR(4, 4.2, 16, 6.6, 2.4), RR(4, 13.2, 16, 6.6, 2.4), 'M12.5,7.5H16.5', 'M12.5,16.5H16.5'], solid: [C(8, 7.5, 1.25) + C(8, 16.5, 1.25)] },
  { id: 'regions', cp: 'E909', group: 'page', name: 'Regions (globe)', line: [C(12, 12, 8.5), 'M12,3.5C9.9,5.8 8.8,8.8 8.8,12C8.8,15.2 9.9,18.2 12,20.5', 'M12,3.5C14.1,5.8 15.2,8.8 15.2,12C15.2,15.2 14.1,18.2 12,20.5', 'M3.7,12H20.3'], solid: [] },
  { id: 'networktest', cp: 'EC4A', group: 'page', name: 'Network test (gauge)', line: [arc(12, 14.5, 8.6, 160, 380), 'M12,14.5L16.3,9.6'], solid: [C(12, 14.5, 1.9)] },
  { id: 'accounts', cp: 'E716', group: 'page', name: 'Accounts', line: ['M3.6,20C3.6,16.4 5.9,14.2 9.2,14.2C12.5,14.2 14.8,16.4 14.8,20', 'M15.4,4.9C17.1,5.3 18.2,6.7 18.2,8.4C18.2,10.1 17.1,11.5 15.4,11.9', 'M17,14.6C19.1,15.2 20.4,17.2 20.4,20'], solid: [C(9.2, 8.4, 3.4)] },
  { id: 'profiles', cp: 'E77B', group: 'page', name: 'Profiles (and Change profile)', line: [RR(3, 5, 18, 14, 2.5), 'M5.9,16C6.4,14.4 7.6,13.6 9,13.6C10.4,13.6 11.6,14.4 12.1,16', 'M14.5,10H18', 'M14.5,14H17'], solid: [C(9, 10.2, 2.1)] },
  { id: 'idle', cp: 'E916', group: 'page', name: 'Idle (a stopwatch that plays: hours counted)', line: [C(12, 13.4, 7.4), 'M10,2.8H14', 'M12,2.8V6'], solid: ['M10.5,10.5L15.2,13.4L10.5,16.3Z'] },
  { id: 'achievements', cp: 'E7C1', group: 'page', name: 'Achievements (trophy)', line: ['M7.5,4H16.5V9.4C16.5,12 14.5,14.2 12,14.2C9.5,14.2 7.5,12 7.5,9.4Z', 'M7.5,6H4.8V7.2C4.8,9 6,10.4 7.7,10.7', 'M16.5,6H19.2V7.2C19.2,9 18,10.4 16.3,10.7', 'M12,14.2V17.4'], solid: [RR(8.2, 17.4, 7.6, 3.1, 1)] },
  { id: 'cleanup', cp: 'EA99', group: 'page', name: 'Steam cleanup (broom)', line: ['M12,3.4L12,9.6', 'M9,12.1L5.9,19.4C9.9,20.5 14.1,20.5 18.1,19.4L15,12.1', 'M10.2,15L9.3,18.9', 'M13.8,15L14.7,18.9'].map(d => turn(d, 36, 1.0, 2.05, -1.2)), solid: [turn('M8.4,9.6L15.6,9.6L15.6,12.1L8.4,12.1Z', 36, 1.0, 2.05, -1.2)] },
  { id: 'configs', cp: 'E8F1', group: 'page', name: 'Configs (file with sliders)', line: ['M13.8,3H6.6C5.5,3 4.6,3.9 4.6,5V19C4.6,20.1 5.5,21 6.6,21H17.4C18.5,21 19.4,20.1 19.4,19V8.6Z', 'M13.8,3V8.6H19.4', 'M8,12.4H16', 'M8,17H16'], solid: [C(10.2, 12.4, 1.7) + C(13.8, 17, 1.7)] },
  { id: 'crosshairs', cp: 'E710', group: 'page', name: 'Crosshairs (CS2 crosshair in its preview tile)', line: [RR(3.2, 3.2, 17.6, 17.6, 3.6), 'M12,5.8V9', 'M12,15V18.2', 'M5.8,12H9', 'M15,12H18.2'], solid: [C(12, 12, 1.3)] },
  { id: 'automations', cp: 'E9F5', group: 'page', name: 'Automations (a loop round a bolt: it runs by itself)', line: arrowArc(12, 12, 8.6, -55, 235), solid: ['M13,6.6L8.7,12.6H11.7L11,17.4L15.3,11.4H12.3Z'] },
  { id: 'log', cp: 'E81C', group: 'page', name: 'Log (events, the latest first)', line: ['M9.8,6.6H19.4', 'M4.6,12H19.4', 'M4.6,17.4H15'], solid: [C(5.6, 6.6, 1.7)] },
  { id: 'settings', cp: 'E713', group: 'page', name: 'Settings (gear)', line: [gear(), C(12, 12, 2.9)], solid: [] },
  // ---- Sidebar: groups
  { id: 'g-network', cp: 'E774', group: 'group', name: 'Network group (the mast: mobile data)', line: ['M12,10V20.8', 'M8.8,6.8A4.5,4.5 0 0,0 8.8,13.2', 'M15.2,6.8A4.5,4.5 0 0,1 15.2,13.2', 'M5.9,3.9A8.6,8.6 0 0,0 5.9,16.1', 'M18.1,3.9A8.6,8.6 0 0,1 18.1,16.1'], solid: [C(12, 10, 2)] },
  { id: 'g-cs2', cp: 'F272', group: 'group', name: 'CS2 group (scope)', line: [C(12, 12, 7.6), 'M12,2.8V7', 'M12,17V21.2', 'M2.8,12H7', 'M17,12H21.2'], solid: [C(12, 12, 1.6)] },
  { id: 'g-integrations', cp: 'E95F', group: 'group', name: 'Integrations group (plug)', line: ['M9.2,3.4V7.4', 'M14.8,3.4V7.4', 'M6.6,7.4H17.4V10.8C17.4,13.8 15,16.2 12,16.2C9,16.2 6.6,13.8 6.6,10.8Z', 'M12,16.2V20.8'], solid: [] },
  // ---- Top bar and system
  { id: 'search', cp: 'E721', group: 'bar', name: 'Search', line: [C(10.6, 10.6, 6.6), 'M15.4,15.4L20.4,20.4'], solid: [] },
  { id: 'bell', cp: 'EA8F', group: 'bar', name: 'Notifications (bell)', line: ['M6,16.6V11C6,7.7 8.7,5 12,5C15.3,5 18,7.7 18,11V16.6L19.6,18.2H4.4Z', 'M12,3V5', 'M10,20.6C10.4,21.2 11.1,21.6 12,21.6C12.9,21.6 13.6,21.2 14,20.6'], solid: [] },
  { id: 'bolt', cp: 'E945', group: 'bar', name: 'Quick actions (bolt)', line: ['M13.3,3L5.6,13.3H11.6L10.7,21L18.4,10.7H12.4Z'], solid: [] },
  { id: 'sync', cp: 'E895', group: 'bar', name: 'Change IP & rejoin, activity (sync)', line: [arc(12, 12, 7.6, 200, 330), 'M18.6,4.6V8.4H14.8', arc(12, 12, 7.6, 20, 150), 'M5.4,19.4V15.6H9.2'], solid: [] },
  { id: 'refresh', cp: 'E72C', group: 'bar', name: 'Change IP, refresh', line: [arc(12, 12, 8, -25, 270), 'M9.4,1.6L12,4L9.4,6.4'], solid: [] },
  { id: 'switch', cp: 'E8AB', group: 'bar', name: 'Log in, switch account', line: ['M4,8H18.5', 'M15,4.5L18.5,8L15,11.5', 'M20,16H5.5', 'M9,12.5L5.5,16L9,19.5'], solid: [] },
  { id: 'star', cp: 'E734', group: 'bar', name: 'Pin, favourite (off)', line: [star()], solid: [] },
  { id: 'starfill', cp: 'E735', group: 'bar', name: 'Pinned, favourite (on)', line: [star()], solid: [star()] },
  { id: 'chevdown', cp: 'E70D', group: 'bar', name: 'Chevron down', line: ['M6,9.2L12,15.2L18,9.2'], solid: [] },
  { id: 'chevup', cp: 'E70E', group: 'bar', name: 'Chevron up', line: ['M6,14.8L12,8.8L18,14.8'], solid: [] },
  { id: 'chevright', cp: 'E76C', group: 'bar', name: 'Chevron right', line: ['M9.2,6L15.2,12L9.2,18'], solid: [] },
  // ---- States, notices, toasts
  { id: 'ok', cp: 'E73E', group: 'state', name: 'OK (tick)', line: ['M4.6,12.6L9.4,17.4L19.4,7'], solid: [] },
  { id: 'info', cp: 'E946', group: 'state', name: 'Info', line: [C(12, 12, 8.8), 'M12,11V16.6'], solid: [C(12, 7.9, 1.25)] },
  { id: 'warn', cp: 'E7BA', group: 'state', name: 'Warning', line: ['M10.3,4.2C11.1,2.9 12.9,2.9 13.7,4.2L20.9,16.9C21.7,18.3 20.7,20 19.1,20H4.9C3.3,20 2.3,18.3 3.1,16.9Z', 'M12,9.2V13.4'], solid: [C(12, 16.5, 1.2)] },
  { id: 'error', cp: 'E783', group: 'state', name: 'Error', line: [C(12, 12, 8.8), 'M9.2,9.2L14.8,14.8', 'M14.8,9.2L9.2,14.8'], solid: [] },
  { id: 'phone', cp: 'E8EA', group: 'state', name: 'Phone', line: [RR(6.8, 2.8, 10.4, 18.4, 2.6), 'M10.6,17.8H13.4'], solid: [] },
  { id: 'clock', cp: 'E823', group: 'state', name: 'Waiting (clock)', line: [C(12, 12, 8.8), 'M12,7.4V12L15.1,14'], solid: [] },
  { id: 'lock', cp: 'E72E', group: 'state', name: 'Lock', line: [RR(5, 10.4, 14, 10.4, 2.5), 'M8,10.4V8C8,5.8 9.8,4 12,4C14.2,4 16,5.8 16,8V10.4'], solid: [C(12, 15.6, 1.5)] },
  // ---- Actions in buttons and menus
  { id: 'copy', cp: 'E8C8', group: 'action', name: 'Copy', line: [RR(8.4, 8.4, 11.8, 11.8, 2.5), 'M15.6,8.4V6.3C15.6,4.9 14.5,3.8 13.1,3.8H6.3C4.9,3.8 3.8,4.9 3.8,6.3V13.1C3.8,14.5 4.9,15.6 6.3,15.6H8.4'], solid: [] },
  { id: 'delete', cp: 'E74D', group: 'action', name: 'Delete, remove', line: ['M4,6.6H20', 'M9.4,6.6V5C9.4,4.1 10.1,3.4 11,3.4H13C13.9,3.4 14.6,4.1 14.6,5V6.6', 'M6.1,6.6L7,18.9C7.1,20 8,20.8 9.1,20.8H14.9C16,20.8 16.9,20 17,18.9L17.9,6.6', 'M10.1,10.6V16.6', 'M13.9,10.6V16.6'], solid: [] },
  { id: 'edit', cp: 'E70F', group: 'action', name: 'Edit, note', line: ['M4,20L4.9,15.8L15.5,5.2C16.4,4.3 17.8,4.3 18.7,5.2L18.8,5.3C19.7,6.2 19.7,7.6 18.8,8.5L8.2,19.1Z', 'M13.8,6.9L17.1,10.2'], solid: [] },
  { id: 'rename', cp: 'E8AC', group: 'action', name: 'Rename (text and its cursor)', line: ['M3.8,8.4H11.2', 'M3.8,12H11.2', 'M3.8,15.6H8.6', 'M16.4,4.2V19.8', 'M14.2,4.2H18.6', 'M14.2,19.8H18.6'], solid: [] },
  { id: 'add', cp: 'F8B1', group: 'action', name: 'Add, new', line: ['M12,5V19', 'M5,12H19'], solid: [] },
  { id: 'cancel', cp: 'E711', group: 'action', name: 'Clear, cancel', line: ['M6.4,6.4L17.6,17.6', 'M17.6,6.4L6.4,17.6'], solid: [] },
  { id: 'more', cp: 'E712', group: 'action', name: 'More', line: [], solid: [C(5.8, 12, 1.6) + C(12, 12, 1.6) + C(18.2, 12, 1.6)] },
  { id: 'eye', cp: 'E7B3', group: 'action', name: 'Show, follow', line: ['M2.8,12C5,7.8 8.3,5.6 12,5.6C15.7,5.6 19,7.8 21.2,12C19,16.2 15.7,18.4 12,18.4C8.3,18.4 5,16.2 2.8,12Z'], solid: [C(12, 12, 2.8)] },
  { id: 'hide', cp: 'ED1A', group: 'action', name: 'Hide', line: ['M9.6,6C10.4,5.7 11.2,5.6 12,5.6C15.7,5.6 19,7.8 21.2,12C20.6,13.2 19.9,14.2 19.1,15.1', 'M15.8,17.4C14.6,18 13.3,18.4 12,18.4C8.3,18.4 5,16.2 2.8,12C3.7,10.2 4.9,8.8 6.2,7.7', 'M4,4L20,20', 'M10,10.1A2.8,2.8 0 0,0 13.9,14'], solid: [] },
  { id: 'external', cp: 'E8A7', group: 'action', name: 'Open outside the app', line: ['M14,3.8H20.2V10', 'M20.2,3.8L11.4,12.6', 'M17.6,13.8V18C17.6,19.4 16.5,20.5 15.1,20.5H6C4.6,20.5 3.5,19.4 3.5,18V8.9C3.5,7.5 4.6,6.4 6,6.4H10.2'], solid: [] },
  { id: 'play', cp: 'E768', group: 'action', name: 'Join, open CS2', line: ['M7.6,5.2C7.6,4.4 8.5,3.9 9.2,4.4L18.7,11.2C19.3,11.6 19.3,12.4 18.7,12.8L9.2,19.6C8.5,20.1 7.6,19.6 7.6,18.8Z'], solid: [] },
  { id: 'undo', cp: 'E7A7', group: 'action', name: 'Undo, restore', line: ['M8.6,4.8L4.4,9L8.6,13.2', 'M4.4,9H14.4C17.5,9 20,11.5 20,14.6C20,17.7 17.5,20.2 14.4,20.2H10.6'], solid: [] },
  { id: 'flag', cp: 'F8B0', group: 'action', name: 'Flag a player', line: ['M5.6,21V4', 'M5.6,4.6H17.8L15.2,9.1L17.8,13.6H5.6'], solid: [] },
  { id: 'share', cp: 'E72D', group: 'action', name: 'Share', line: ['M8.3,10.9L15.7,6.6', 'M8.3,13.1L15.7,17.4'], solid: [C(17.8, 5.4, 2.4) + C(6.2, 12, 2.4) + C(17.8, 18.6, 2.4)] },
  { id: 'import', cp: 'E8B5', group: 'action', name: 'Import', line: ['M12,3.6V14', 'M7.6,9.6L12,14L16.4,9.6', 'M4,15V18C4,19.4 5.1,20.5 6.5,20.5H17.5C18.9,20.5 20,19.4 20,18V15'], solid: [] },
  { id: 'export', cp: 'EDE1', group: 'action', name: 'Export', line: ['M12,14V3.6', 'M7.6,8L12,3.6L16.4,8', 'M4,15V18C4,19.4 5.1,20.5 6.5,20.5H17.5C18.9,20.5 20,19.4 20,18V15'], solid: [] },
  { id: 'picture', cp: 'E8B9', group: 'action', name: 'Picture, look', line: [RR(3, 4.4, 18, 15.2, 2.5), 'M3.6,17.4L9,12.2L13,16L15.8,13.4L20.4,17.6'], solid: [C(15.6, 8.8, 1.6)] },
  { id: 'photo', cp: 'E91B', group: 'action', name: 'Photo (big, empty pictures)', line: [RR(3, 4.4, 18, 15.2, 2.5), 'M3.6,17.4L9,12.2L13,16L15.8,13.4L20.4,17.6'], solid: [C(15.6, 8.8, 1.6)] },
  { id: 'key', cp: 'E8D7', group: 'action', name: 'Permissions, key', line: [C(8, 15.6, 4.2), 'M11,12.6L19.6,4', 'M16.2,7.4L18.6,9.8', 'M13.9,9.7L15.6,11.4'], solid: [] },
  { id: 'cmd', cp: 'E756', group: 'action', name: 'Command, console', line: [RR(3, 4.4, 18, 15.2, 2.5), 'M7.4,9.6L10.2,12.2L7.4,14.8', 'M12.4,15H16.6'], solid: [] },
  { id: 'help', cp: 'E897', group: 'action', name: 'Help', line: [C(12, 12, 8.8), 'M9.6,9.6C9.6,8.3 10.7,7.2 12,7.2C13.3,7.2 14.4,8.3 14.4,9.6C14.4,11.3 12,11.6 12,13.6'], solid: [C(12, 16.7, 1.2)] },
  { id: 'chart', cp: 'E9D2', group: 'action', name: 'csstats.gg (bars)', line: ['M5,20V13.4', 'M10,20V8.6', 'M15,20V11.4', 'M20,20V4.6'], solid: [] },
  { id: 'pulse', cp: 'E9D9', group: 'action', name: 'Leetify (pulse)', line: ['M3,12.4H7L9.6,6.2L14.2,18.4L16.8,12.4H21'], solid: [] },
  { id: 'clear', cp: 'E894', group: 'action', name: 'Untick all (an empty box)', line: [RR(3.6, 3.6, 16.8, 16.8, 3)], solid: [] },
  { id: 'checkbox', cp: 'E73A', group: 'action', name: 'Tick all', line: [RR(3.6, 3.6, 16.8, 16.8, 3), 'M7.8,12.2L10.8,15.2L16.4,9.2'], solid: [] },
  { id: 'up', cp: 'E74A', group: 'action', name: 'Arrow up', line: ['M12,20V4', 'M6,10L12,4L18,10'], solid: [] },
  { id: 'down', cp: 'E74B', group: 'action', name: 'Arrow down', line: ['M12,4V20', 'M6,14L12,20L18,14'], solid: [] },
  { id: 'link', cp: 'E71B', group: 'action', name: 'Link', line: ['M10.4,13.6C11.6,14.8 13.6,14.8 14.8,13.6L18.6,9.8C19.8,8.6 19.8,6.6 18.6,5.4C17.4,4.2 15.4,4.2 14.2,5.4L13,6.6', 'M13.6,10.4C12.4,9.2 10.4,9.2 9.2,10.4L5.4,14.2C4.2,15.4 4.2,17.4 5.4,18.6C6.6,19.8 8.6,19.8 9.8,18.6L11,17.4'], solid: [] },
  { id: 'unread', cp: 'E7C3', group: 'action', name: 'Mark as unread', line: [RR(3.4, 5.4, 15.2, 13.2, 2.5), 'M3.8,7.2L11,12L14.4,9.7'], solid: [C(19.4, 5.6, 2.6)] },
  { id: 'fingerprint', cp: 'E928', group: 'action', name: 'Check this file (a file with a tick)', line: ['M13.8,3H6.6C5.5,3 4.6,3.9 4.6,5V19C4.6,20.1 5.5,21 6.6,21H17.4C18.5,21 19.4,20.1 19.4,19V8.6Z', 'M13.8,3V8.6H19.4', 'M8.4,14.6L11,17.2L15.8,12.2'], solid: [] },
];

// ---- the build: icons -> outlines (WPF: each icon's lines widened and joined with its solid parts) -> TrueType
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { writeFileSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { execFileSync } from 'node:child_process';

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const here = dirname(fileURLToPath(import.meta.url));
  const out = process.argv[2] || join(here, '../../src/Assets/Fonts/PickrouteIcons.ttf');
  const tmp = mkdtempSync(join(tmpdir(), 'icons-'));
  const src = join(tmp, 'icons.json'), outlines = join(tmp, 'outlines.json');
  const [x0, y0, size] = VB.split(' ').map(Number);
  writeFileSync(src, JSON.stringify({ W, x0, y0, size, upm: 2048, icons: ICONS.map(i => ({ cp: i.cp, id: i.id, line: i.line, solid: i.solid })) }));
  execFileSync('dotnet', ['run', join(here, 'Outline.cs'), '--', src, outlines], { stdio: 'inherit' });
  execFileSync('python', [join(here, 'build.py'), outlines, out], { stdio: 'inherit' });
  console.log(`${ICONS.length} icons -> ${out}`);
}
