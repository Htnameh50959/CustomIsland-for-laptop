// Runs inside the headless GNOME Shell that tests/shell.sh starts: asks real questions
// with notify-send, answers them on the island, and photographs every view.
import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Shell from 'gi://Shell';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

const OUT = `${GLib.getenv('ISLAND_OUT')}/`;
const UUID = 'custom-island@hemanth';
const wait = ms => new Promise(r => GLib.timeout_add(0, ms, () => {
    r();
    return false;
}));
const themed = name => new Gio.ThemedIcon({name});
const lines = [];
let failed = 0;
let started = false;
function say(text) {
    lines.push(text);
    console.log(`ISLAND ${text}`);
}
function check(ok, what) {
    say(`${ok ? 'PASS' : 'FAIL'}  ${what}`);
    failed += ok ? 0 : 1;
}
const ext = () => Main.extensionManager.lookup(UUID);
const isl = () => ext().stateObj?._island;
async function until(test, ms = 3000) {
    for (let t = 0; t < ms && !test(); t += 50)
        await wait(50);
    return !!test();
}

// ------------------------------------------------------------- senders --
class Asked {
    constructor(title, args = []) {
        this.answer = null;
        this.proc = Gio.Subprocess.new(['notify-send', '--app-name', 'PhoneLink', '--icon', 'document-send', '--urgency', 'critical',
            '--expire-time', '60000', '-A', 'decline=Decline', '-A', 'accept=Accept', '--wait', ...args, title, '4.2 MB\nholiday.jpg'], Gio.SubprocessFlags.STDOUT_PIPE);
        this.proc.communicate_utf8_async(null, null, (p, res) => {
            this.answer = (p.communicate_utf8_finish(res)[1] ?? '').trim();
        });
    }
    withdraw() { // as PhoneLink does when a minute is over
        this.proc.send_signal(2);
    }
}
const send = (...args) => Gio.Subprocess.new(['notify-send', ...args], Gio.SubprocessFlags.NONE);
// from one program: GNOME puts these under one app
const notify = (title, urgency = 1, actions = [], replaces = 0) => new Promise(r => Gio.DBus.session.call('org.freedesktop.Notifications', '/org/freedesktop/Notifications', 'org.freedesktop.Notifications', 'Notify',
    new GLib.Variant('(susssasa{sv}i)', ['One app', replaces, 'phone', title, 'text', actions, {urgency: new GLib.Variant('y', urgency)}, -1]), null, 0, -1, null, (c, res) => r(c.call_finish(res).deepUnpack()[0])));
const close = id => Gio.DBus.session.call('org.freedesktop.Notifications', '/org/freedesktop/Notifications', 'org.freedesktop.Notifications', 'CloseNotification', new GLib.Variant('(u)', [id]), null, 0, -1, null, null);

// -------------------------------------------------- what's on the island --
function labels(actor, found = []) {
    if (actor.visible === false)
        return found;
    if (actor instanceof St.Button && actor.label)
        found.push(actor);
    actor.get_children().forEach(c => labels(c, found));
    return found;
}
const buttons = () => labels(isl()._views.notif);
const names = () => buttons().map(b => b.label).join(' ');
const asks = title => {
    const i = isl();
    return !!i && i._current === 'notif' && i.visible && i.mapped && i.opacity > 200 && i.width > 100 && i._notifTitle.text === title && names() === 'Decline Accept';
};
const press = label => buttons().find(b => b.label === label)?.emit('clicked', 1);
async function clean() {
    for (const s of Main.messageTray.getSources())
        s.destroy();
    if (isl()) {
        isl()._notifQueue = [];
        isl()._endActivity();
    }
    await wait(700);
}
const sizes = {};
function shot(name) {
    return new Promise(r => {
        const m = Main.layoutManager.primaryMonitor;
        const f = Gio.File.new_for_path(`${OUT}island-${name}.png`).replace(null, false, 0, null);
        const s = new Shell.Screenshot();
        const k = St.ThemeContext.get_for_stage(global.stage).scale_factor;
        s.screenshot_area(m.x + Math.round(m.width / 2) - 340 * k, 0, 680 * k, 330 * k, f, (o, res) => {
            try {
                s.screenshot_area_finish(res);
            } catch (e) {
                say(`no picture of ${name}: ${e.message}`);
            }
            f.close(null);
            r();
        });
    });
}
async function take(name, ms = 1100) {
    await wait(ms);
    const i = isl();
    sizes[name] = `${i._current} ${i.width}x${i.height} at ${i.x},${i.y}`;
    await shot(name);
}
async function test(name, run) {
    try {
        await run();
    } catch (e) {
        check(false, `${name}: ${e.message} ${e.stack?.split('\n')[0]}`);
    }
    await clean();
}

// ------------------------------------------------------------ the tests --
async function prompts() {
    const title = 'Pixel 8 wants to send you holiday.jpg';
    await test('plain', async () => {
        const q = new Asked(title);
        check(await until(() => asks(title)), 'a question shows, open, with its buttons');
        await take('prompt', 900);
        press('Accept');
        check(await until(() => q.answer !== null) && q.answer === 'accept', 'Accept reaches the sender');
        check(await until(() => isl()._current !== 'notif'), 'and the question goes');
    });
    await test('decline', async () => {
        const q = new Asked(title);
        await until(() => asks(title));
        press('Decline');
        check(await until(() => q.answer !== null) && q.answer === 'decline', 'Decline reaches the sender');
    });
    await test('withdrawn', async () => {
        const q = new Asked(title);
        await until(() => asks(title));
        q.withdraw();
        check(await until(() => isl()._current !== 'notif'), 'a question its sender takes back goes');
    });
    await test('over a card', async () => {
        send('Hello', 'An ordinary message');
        await until(() => isl()._current === 'notif');
        const q = new Asked(title);
        check(await until(() => asks(title)), 'a question takes over from an ordinary card');
        send('Hello again', 'Another one');
        await wait(4000);
        check(asks(title), 'and ordinary cards wait behind it');
        press('Accept');
        check(await until(() => q.answer === 'accept'), 'and it can be answered');
    });
    await test('no animations', async () => {
        const s = new Gio.Settings({schema_id: 'org.gnome.desktop.interface'});
        s.set_boolean('enable-animations', false);
        await wait(300);
        send('Hello', 'An ordinary message');
        await until(() => isl()._current === 'notif');
        new Asked(title);
        check(await until(() => asks(title)), 'a question over a card with animations switched off');
        s.set_boolean('enable-animations', true);
    });
    await test('do not disturb', async () => {
        const s = new Gio.Settings({schema_id: 'org.gnome.desktop.notifications'});
        s.set_boolean('show-banners', false);
        await wait(300);
        new Asked(title);
        check(await until(() => asks(title), 5000), 'a question during Do Not Disturb');
        s.set_boolean('show-banners', true);
        await wait(500);
        check(asks(title), 'and it stays when that is switched');
    });
    await test('other things', async () => {
        new Asked(title);
        await until(() => asks(title));
        Main.osdWindowManager.show(0, themed('audio-volume-high-symbolic'), null, 0.4, 1);
        isl()._onCopied('https://example.com/a');
        isl().showTransfer({direction: 'send', peer: 'Pixel 8', files: 1, done: 5, total: 5, finished: true});
        await wait(1200);
        check(asks(title), 'volume, copies and a finished transfer leave it there');
    });
    await test('two', async () => {
        const [a, b] = [new Asked('First question')];
        await until(() => asks('First question'));
        const second = new Asked('Second question');
        await wait(1200);
        check(asks('First question'), 'a second question waits');
        press('Accept');
        check(await until(() => a.answer === 'accept') && await until(() => asks('Second question')), 'and shows after the first');
        await wait(1500);
        check(asks('Second question'), 'and stays');
        press('Decline');
        check(await until(() => second.answer === 'decline') && b === undefined, 'and gets its own answer');
    });
    await test('pile', async () => {
        const first = new Asked('First question');
        await until(() => asks('First question'));
        new Asked('Second question');
        await wait(400);
        for (let i = 0; i < 5; i++)
            send(`Message ${i}`, 'text');
        await wait(1000);
        press('Accept');
        await until(() => first.answer === 'accept');
        check(await until(() => asks('Second question')), 'a question is not lost in a pile of messages');
    });
    await test('read', async () => {
        const first = new Asked('First question');
        await until(() => asks('First question'));
        new Asked('Second question');
        await wait(600);
        Main.panel.statusArea.dateMenu.menu.open(false); // GNOME marks all as seen
        await wait(600);
        Main.panel.statusArea.dateMenu.menu.close(false);
        press('Accept');
        await until(() => first.answer === 'accept');
        check(await until(() => asks('Second question')), 'nor by opening the calendar');
    });
    await test('one app', async () => {
        await notify('Ring', 2, ['stop', 'Stop']);
        await until(() => isl()._current === 'notif');
        for (let i = 0; i < 4; i++)
            await notify(`Message ${i}`);
        await wait(500);
        check(isl()._current === 'notif' && names() === 'Stop', 'nor when its app sends four more');
    });
    await test('scroll', async () => {
        new Asked(title);
        await until(() => asks(title));
        send('Hello', 'An ordinary message');
        await wait(600);
        const [x, y] = [isl().x + 30, isl().y + 20];
        const mouse = Clutter.get_default_backend().get_default_seat().create_virtual_device(Clutter.InputDeviceType.POINTER_DEVICE);
        mouse.notify_absolute_motion(GLib.get_monotonic_time(), x, y);
        await wait(200);
        mouse.notify_discrete_scroll(GLib.get_monotonic_time(), Clutter.ScrollDirection.DOWN, Clutter.ScrollSource.WHEEL);
        await wait(800);
        check(asks(title), 'nor by scrolling');
        mouse.notify_absolute_motion(GLib.get_monotonic_time(), 5, 700);
        await wait(300);
    });
    await test('off and on', async () => {
        const q = new Asked(title);
        await until(() => asks(title));
        // what the lock screen does to extensions
        Main.extensionManager.disableExtension(UUID);
        await wait(700);
        Main.extensionManager.enableExtension(UUID);
        check(await until(() => asks(title), 5000), 'it is back after the island was off (locked screen)');
        press('Accept');
        check(await until(() => q.answer === 'accept'), 'and can be answered');
    });
    await test('settings', async () => {
        new Asked(title);
        await until(() => asks(title));
        const s = ext().stateObj._settings;
        s.set_int('top-gap', 7);
        await wait(1200);
        check(asks(title), 'and after a setting built the island again');
        s.reset('top-gap');
        await wait(600);
    });
    await test('fullscreen', async () => {
        const app = Gio.Subprocess.new(['gjs', '-m', `${GLib.getenv('ISLAND_TESTS')}/fullscreen.js`], Gio.SubprocessFlags.NONE);
        const full = await until(() => Main.layoutManager.primaryMonitor.inFullscreen, 15000);
        check(full, '(a fullscreen window is open)');
        await wait(1000);
        const q = new Asked(title);
        check(await until(() => asks(title)), 'a question shows in front of a fullscreen app');
        await take('prompt-fullscreen', 900);
        press('Accept');
        check(await until(() => q.answer === 'accept'), 'and can be answered there');
        check(await until(() => !isl().visible), 'then the island hides again');
        app.force_exit();
        check(await until(() => isl().visible, 5000), 'and is back afterwards');
        await wait(800);
    });
}

async function others() {
    await test('changed', async () => {
        const id = await notify('Before');
        await until(() => isl()._current === 'notif');
        await notify('After', 1, [], id);
        check(await until(() => isl()._notifTitle.text === 'After'), 'a notification that its app changes is changed on the island');
        close(id);
    });
    await test('keyboard', async () => {
        const q = new Asked('Question');
        await until(() => asks('Question'));
        const keys = Clutter.get_default_backend().get_default_seat().create_virtual_device(Clutter.InputDeviceType.KEYBOARD_DEVICE);
        const key = (k, down) => keys.notify_keyval(GLib.get_monotonic_time(), k, down ? Clutter.KeyState.PRESSED : Clutter.KeyState.RELEASED);
        const hit = async (...all) => {
            all.forEach(k => key(k, true));
            await wait(80);
            all.reverse().forEach(k => key(k, false));
            await wait(250);
        };
        await hit(Clutter.KEY_Super_L, Clutter.KEY_n);
        const at = () => global.stage.get_key_focus();
        check(isl().contains(at()), 'Super+N goes to the island');
        for (let i = 0; i < 4 && at()?.label !== 'Accept'; i++)
            await hit(Clutter.KEY_Tab);
        check(at()?.label === 'Accept', 'Tab goes to its buttons');
        await take('prompt-focus', 100);
        await hit(Clutter.KEY_Return);
        check(await until(() => q.answer === 'accept'), 'Enter answers');
        check(await until(() => Main.modalCount === 0), 'and the keyboard is free again');
        new Asked('Question');
        await until(() => asks('Question'));
        await hit(Clutter.KEY_Super_L, Clutter.KEY_n);
        await hit(Clutter.KEY_Escape);
        check(Main.modalCount === 0 && asks('Question'), 'Escape goes back and leaves the question');
    });
    await test('names', async () => {
        const all = [];
        const walk = a => {
            if (a instanceof St.Button)
                all.push(a);
            a.get_children().forEach(walk);
        };
        walk(isl());
        const bare = all.filter(b => !b.label && !b.accessible_name && b.can_focus && b !== isl()._notifLink);
        check(bare.length === 0, `every button has a name for screen readers (${bare.length} without)`);
    });
}

const note = (o = {}) => ({title: 'Asha', body: 'Are we still on for lunch? The place near the station has a table at one, and here is the menu: https://example.com/menu', urgency: 1, actions: [],
    source: {title: 'Messages', icon: themed('mail-unread-symbolic'), app: null, policy: {showBanners: true}}, connectObject() {}, disconnectObject() {}, destroy() {}, activate() {}, ...o});
const player = {identity: 'Spotify', title: 'Clair de Lune', artist: 'Claude Debussy', status: 'Playing', canGoPrevious: true, canGoNext: true, length: 302e6, artUrl: `file://${OUT}cover.png`, getPosition(cb) {
    cb(83e6);
}, raise() {}, playPause() {}, next() {}, previous() {}};
const media = p => {
    isl()._mpris = {active: p, destroy() {}};
    isl()._onPlayersChanged();
};

// how the size gets from one view to the next, frame by frame
async function motion() {
    const track = async run => {
        const seen = [];
        const id = isl().connect('notify::width', () => seen.push([GLib.get_monotonic_time() / 1000, isl().width]));
        await run();
        await wait(900);
        isl().disconnect(id);
        return seen;
    };
    await test('motion', async () => {
        const set = ext().stateObj._settings;
        set.set_int('osd-ms', 8000);
        const open = await track(() => isl().showOsd(themed('audio-volume-high-symbolic'), null, 0.4, 1));
        const wide = isl().width;
        check(open.length > 8 && Math.max(...open.map(x => x[1])) > wide + 2, `opening springs (${open.length} steps to ${wide})`);
        const shut = await track(() => isl()._endActivity());
        check(Math.min(...shut.map(x => x[1])) >= 2 && shut.every((x, i) => i === 0 || x[1] <= shut[i - 1][1]), 'closing settles without swinging');
        const bent = await track(async () => {
            isl().showOsd(themed('audio-volume-high-symbolic'), null, 0.4, 1);
            await wait(150);
            isl()._onCopied('https://github.com/dotnet/wpf');
        });
        // the biggest change of speed between two steps, against the fastest movement
        const speed = bent.slice(1).map((x, i) => (x[1] - bent[i][1]) / Math.max(1, x[0] - bent[i][0]));
        check(bent.length > 8 && bent.at(-1)[1] === isl().width, `interrupted, it goes on to the new size (${bent.length} steps, up to ${Math.max(...speed).toFixed(1)} px/ms)`);
        set.reset('osd-ms');
        const s = St.Settings.get();
        s.inhibit_animations();
        await wait(1000);
        const still = await track(() => isl().showOsd(themed('audio-volume-high-symbolic'), null, 0.4, 1));
        const places = new Set(still.map(x => x[1]));
        check(places.size <= 1, `with reduced animation it doesn't move (${places.size} step)`);
        s.uninhibit_animations();
    });
}

async function looks() {
    const set = ext().stateObj._settings;
    const end = async () => {
        isl()._notifQueue = [];
        isl()._endActivity();
        await wait(900);
    };
    for (const [k, v] of [['osd-ms', 10000], ['charge-ms', 15000], ['link-ms', 15000], ['notif-ms', 30000]])
        set.set_int(k, v);
    isl().showOsd(themed('audio-volume-medium-symbolic'), null, 0.62, 1);
    await take('osd');
    await end();
    isl().showOsd(themed('input-keyboard-symbolic'), 'Caps Lock on', undefined, 1);
    await take('osd-label');
    await end();
    isl()._chargeText.text = 'Charging';
    isl()._chargePercent.text = '74%';
    isl()._showActivity('charge', 15000);
    await take('charge');
    await end();
    isl().showStatus({icon: themed('audio-headphones-symbolic'), color: '#0a84ff', title: 'WH-1000XM5', value: 'Connected', ms: 15000});
    await take('status');
    await end();
    isl().showStatus({icon: themed('notifications-disabled-symbolic'), color: '#5e5ce6', title: 'Do Not Disturb', value: 'On', ms: 15000});
    await take('dnd');
    await end();
    for (const [n, t] of [['link', 'https://github.com/dotnet/wpf'], ['email', 'asha@example.com'], ['phone', '+91 98765 43210'], ['text', 'meeting notes from Tuesday'], ['secret', 'Tr0ub4dor3xyz']]) {
        isl()._onCopied(t);
        await take(n);
        await end();
    }
    isl()._onNotification(note());
    await take('notif');
    isl()._expandNotification();
    await take('notif-open');
    await end();
    const p = isl()._privacy;
    p._poll = () => {};
    p.micActive = p.cameraActive = p.hotspotOn = true;
    p.hotspotClients = 2;
    isl()._render();
    await take('privacy');
    p.micActive = p.cameraActive = p.hotspotOn = false;
    isl()._render();
    media(player);
    await take('compact');
    isl()._setExpanded(true);
    await take('expanded', 2500);
    media({...player, title: 'A two hour mix', length: 7500e6});
    await take('expanded-long', 1500);
    isl()._setExpanded(false);
    media(null);
    isl()._onNotification(note({body: 'Are we still on for lunch?'}));
    const half = {direction: 'send', peer: 'Pixel 8', files: 3, done: 62e6, total: 100e6, speed: '86 Mbit/s'};
    isl().showTransfer(half);
    await take('transfer-under');
    await end();
    isl().showTransfer({...half, done: 40e6});
    await wait(1000);
    isl().showTransfer(half);
    await take('transfer');
    isl().showTransfer(half);
    isl()._setExpanded(true);
    await take('transfer-open');
    isl().showTransfer({...half, done: 100e6, finished: true});
    await take('transfer-done', 700);
    isl()._setExpanded(false);
    await end();
    set.set_string('position', 'beside-clock');
    await wait(700);
    media(player);
    await take('beside-compact');
    media(null);
    isl()._onNotification(note());
    await take('beside-notif');
    await end();
    set.set_string('position', 'replace-clock');
    await wait(700);
    await take('replace-idle');
    media(player);
    await take('replace-compact');
    set.reset('position');
    await wait(700);
    // a 200 % screen
    St.ThemeContext.get_for_stage(global.stage).scale_factor = 2;
    await wait(1200);
    isl()._onNotification(note());
    await take('scale2-notif');
    await end();
    media(player);
    isl()._setExpanded(true);
    await take('scale2-expanded', 2000);
    media(null);
    St.ThemeContext.get_for_stage(global.stage).scale_factor = 1;
    await wait(1200);
}

export default class IslandTest extends Extension {
    enable() {
        if (started) // GNOME restarts later extensions when an earlier one is switched off
            return;
        started = true;
        this._run().catch(e => check(false, `stopped: ${e.message} ${e.stack}`)).finally(() => {
            say(failed ? `island: ${failed} FAILED` : 'island: all passed');
            GLib.file_set_contents(`${OUT}result.txt`, `${lines.join('\n')}\n\n${JSON.stringify(sizes, null, 1)}\n`);
        });
    }

    disable() {}

    async _run() {
        await wait(5000);
        Main.overview.hide();
        await wait(1500);
        // GNOME switches animations off without a graphics card; most people see them
        const s = St.Settings.get();
        if (!s.enable_animations)
            s.uninhibit_animations();
        say(`(animations are ${s.enable_animations ? 'on' : 'off'})`);
        await prompts();
        await others();
        await motion();
        await looks();
        Main.extensionManager.disableExtension(UUID);
        await wait(500);
        check(!Main.messageTray.bannerBlocked && Main.panel.statusArea.dateMenu.container.opacity === 255, 'switched off, GNOME is as before');
    }
}
