import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Shell from 'gi://Shell';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
const OUT = '/tmp/linux/';
const wait = ms => new Promise(r => GLib.timeout_add(0, ms, () => { r(); return false; }));
const sizes = {};
function shot(name) {
    return new Promise(r => {
        const m = Main.layoutManager.primaryMonitor;
        const f = Gio.File.new_for_path(`${OUT}island-${name}.png`).replace(null, false, 0, null);
        const s = new Shell.Screenshot();
        s.screenshot_area(m.x + Math.round(m.width / 2) - 340, 0, 680, 330, f, (o, res) => { try { s.screenshot_area_finish(res); } catch (e) { console.warn(`SHOT ${name} ${e.message}`); } f.close(null); r(); });
    });
}
const themed = n => new Gio.ThemedIcon({name: n});
const note = (o = {}) => ({title: 'Asha', body: 'Are we still on for lunch? The place near the station has a table at one, and here is the menu: https://example.com/menu', urgency: 1, actions: [],
    source: {title: 'Messages', icon: themed('mail-unread-symbolic'), app: null, policy: {showBanners: true}}, connectObject() {}, disconnectObject() {}, destroy() {}, activate() {}, ...o});
const player = {identity: 'Spotify', title: 'Clair de Lune', artist: 'Claude Debussy', status: 'Playing', canGoPrevious: true, canGoNext: true, length: 302e6, artUrl: 'file:///tmp/cover.png', getPosition(cb) { cb(83e6); }, raise() {}, playPause() {}};
export default class Shots extends Extension {
    enable() { this._run().catch(e => console.warn(`SHOTS ${e.message}\n${e.stack}`)).finally(() => GLib.file_set_contents(`${OUT}done`, JSON.stringify(sizes, null, 1))); }
    disable() {}
    async _run() {
        await wait(5000); Main.overview.hide(); await wait(1500);
        const ext = Main.extensionManager.lookup('custom-island@hemanth').stateObj, set = ext._settings;
        const isl = () => ext._island;
        const end = async () => { isl()._notifQueue = []; isl()._endActivity(); await wait(900); };
        const take = async (name, ms = 1100) => { await wait(ms); const i = isl(); sizes[name] = {view: i._current, x: i.x, y: i.y, w: i.width, h: i.height, panel: Main.panel.height}; await shot(name); };
        for (const [k, v] of [['osd-ms', 10000], ['charge-ms', 15000], ['link-ms', 15000], ['notif-ms', 30000]]) set.set_int(k, v);
        const media = on => { isl()._mpris = {active: on ? player : null, destroy() {}}; isl()._onPlayersChanged(); };
        const st = Main.panel.statusArea; void st;
        set.set_boolean('hide-when-idle', false); await wait(800); await take('idle');
        isl().showOsd(themed('audio-volume-medium-symbolic'), null, 0.62, 1); await take('osd'); await end();
        isl().showOsd(themed('input-keyboard-symbolic'), 'Caps Lock on', undefined, 1); await take('osd-label'); await end();
        isl()._chargeText.text = 'Charging'; isl()._chargePercent.text = '74%'; isl()._showActivity('charge', 15000); await take('charge'); await end();
        isl().showStatus({icon: themed('audio-headphones-symbolic'), color: '#0a84ff', title: 'WH-1000XM5', value: 'Connected', ms: 15000}); await take('status'); await end();
        isl().showStatus({icon: themed('notifications-disabled-symbolic'), color: '#5e5ce6', title: 'Do Not Disturb', value: 'On', ms: 15000}); await take('dnd'); await end();
        isl().showTransfer({direction: 'send', peer: 'Pixel 8', files: 3, done: 62, total: 100, speed: '86 Mbit/s'}); await take('transfer'); await end();
        for (const [n, t] of [['link', 'https://github.com/dotnet/wpf'], ['email', 'asha@example.com'], ['phone', '+91 98765 43210'], ['text', 'meeting notes from Tuesday'], ['secret', 'Tr0ub4dor3xyz']]) { isl()._onCopied(t); await take(n); await end(); }
        isl()._onNotification(note()); await take('notif'); isl()._expandNotification(); await take('notif-open'); await end();
        isl()._onNotification(note({title: 'Mom', body: 'Incoming call', urgency: 3, source: {title: 'Phone', icon: themed('call-start-symbolic')}, actions: [{label: 'Decline', activate() {}}, {label: 'Accept', activate() {}}]})); await take('prompt'); await end();
        const p = isl()._privacy; p.micActive = p.cameraActive = p.hotspotOn = true; p.hotspotClients = 2; isl()._render(); await take('privacy'); p.micActive = p.cameraActive = p.hotspotOn = false; isl()._render();
        media(true); await take('compact'); isl()._setExpanded(true); await take('expanded', 2500); isl()._setExpanded(false);
        set.set_string('position', 'beside-clock'); await wait(700); media(true); await take('beside-compact'); media(false); isl()._onNotification(note()); await take('beside-notif'); await end();
        set.set_string('position', 'replace-clock'); await wait(700); await take('replace-idle'); media(true); await take('replace-compact');
    }
}
