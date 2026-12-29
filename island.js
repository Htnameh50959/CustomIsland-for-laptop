// The island itself: one black pill that springs between "views".
//
//   idle      – the clock (click opens the calendar, like the normal clock)
//   compact   – album art · time · equalizer, while media is playing/paused
//   expanded  – full player on hover (art, title, progress, controls)
//   osd       – volume / brightness / caps-lock etc. (replaces GNOME's OSD)
//   notif     – incoming notification (replaces GNOME's banner); calls /
//               navigation / timers stay as sticky live activities
//   transfer  – files moving to or from the phone; hover for the details
//   charge    – charger plugged in
//   link      – Copy & Go: Open / Call / Message / New contact / Search / …
//   privacy   – mic and/or camera in use (sticky while active)
//   hotspot   – Wi-Fi hotspot on / connected devices (sticky while active)
//
// Activities (osd/notif/charge) temporarily take over, then it falls back.

import Atk from 'gi://Atk';
import Clutter from 'gi://Clutter';
import GdkPixbuf from 'gi://GdkPixbuf';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import GnomeDesktop from 'gi://GnomeDesktop';
import Meta from 'gi://Meta';
import Pango from 'gi://Pango';
import Soup from 'gi://Soup?version=3.0';
import Shell from 'gi://Shell';
import St from 'gi://St';

import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as CtrlAltTab from 'resource:///org/gnome/shell/ui/ctrlAltTab.js';

import {MprisWatcher} from './mpris.js';
import {PrivacyMonitor} from './privacy.js';
import {springAt, fmtSize, fmtLeft} from './motion.js';

// ---------------------------------------------------------------- settings --
// Defaults only: extension.js fills these from GSettings (see keys.js / prefs.js).
export const CONFIG = {
    MEDIA_PLAYERS: '',            // comma separated apps to show; empty = every player
    HIDE_VIDEOS: true,            // sound only: skip browsers, video apps and video files
    SUPPRESS_GNOME_OSD: true,     // show volume/brightness only in the island
    SUPPRESS_GNOME_BANNERS: true, // show notifications only in the island
    NOTIF_SHOW_LOW_URGENCY: true, // also show apps' "low priority" notifications
    NOTIF_QUEUE_MAX: 20,          // held back while a fullscreen app is in front
    NOTIF_RESPECT_DND: true,      // Do Not Disturb holds back non-critical ones
    NOTIF_RESPECT_APP_SETTINGS: false, // honour per-app "pop-ups off" in Settings
    SHOW_CHARGING: true,
    PRIVACY_INDICATORS: true,     // mic / camera in-use pills
    HOTSPOT_DEVICES: true,        // hotspot on / connected-device count
    COPIED_LINKS: true,           // offer to open a link/email right after it's copied
    LINK_MS: 5000,
    HOVER_EXPAND_MS: 180,
    HOVER_COLLAPSE_MS: 380,
    OSD_MS: 1600,
    NOTIF_MS: 4500,
    NOTIF_MIN_READ_MS: 1800, // a pop-up stays at least this long before the next one replaces it
    LIVE_MS: 4500,      // sticky live activities auto-close after this
    CHARGE_MS: 3000,
    SPRING_MS: 620,
    // 'below'         – float under the top bar, centred
    // 'beside-clock'  – inside the top bar, next to the date & time
    // 'replace-clock' – inside the top bar, in place of the date & time
    POSITION: 'below',
    CLOCK_SIDE: 'right',          // beside-clock: 'left' or 'right' of the date & time
    BESIDE_GAP: 8,                // beside-clock: px between the date & time and the pill
    TOP_GAP: 6,                   // px between the top bar (or screen top) and the pill
    PILL_HEIGHT: 32,              // pill height when it floats under the top bar
    IDLE_WIDTH: 0,                // empty idle pill width (0 = a round dot as tall as the pill)
    HIDE_WHEN_IDLE: true,         // vanish when there's nothing to show (not in replace-clock)
    MAX_RADIUS: 30,
    EXPANDED_WIDTH: 400,
    NOTIF_WIDTH: 380,
    NOTIF_GAP: 0,                 // extra padding inside notifications (px)
    STATUS_WIDTH: 260,            // privacy / hotspot / charging-style pills
    OSD_TRACK_WIDTH: 150,
};

const Urgency = {LOW: 0, CRITICAL: 3};

// A question that needs an answer: urgent, with buttons ("Accept" / "Decline").
// It stays on the island until it's answered, closed or withdrawn by its sender.
const isPrompt = n => n?.urgency === Urgency.CRITICAL && (n.actions?.length ?? 0) > 0;
// Prompts closed with ✕: not brought back when the island is built again.
const closedPrompts = new WeakSet();

// GNOME 48 moved these to the compositor.
function disableUnredirect() {
    if (global.compositor?.disable_unredirect)
        global.compositor.disable_unredirect();
    else
        Meta.disable_unredirect_for_display(global.display);
}
function enableUnredirect() {
    if (global.compositor?.enable_unredirect)
        global.compositor.enable_unredirect();
    else
        Meta.enable_unredirect_for_display(global.display);
}

function fmtTime(us) {
    if (!us || us < 0)
        return '0:00';
    const s = Math.floor(us / 1e6);
    const two = n => String(n).padStart(2, '0');
    const [h, m] = [Math.floor(s / 3600), Math.floor(s / 60) % 60];
    return h ? `${h}:${two(m)}:${two(s % 60)}` : `${m}:${two(s % 60)}`;
}

function themed(name) {
    return new Gio.ThemedIcon({name});
}

// Average colour of an image, biased toward saturated pixels, lifted so it is
// readable on black. Returns a CSS colour or null.
function accentFromImage(path) {
    try {
        const pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(path, 16, 16, false);
        const px = pb.get_pixels();
        const n = pb.get_n_channels();
        const rs = pb.get_rowstride();
        let r = 0, g = 0, b = 0, wsum = 0;
        for (let y = 0; y < pb.get_height(); y++) {
            for (let x = 0; x < pb.get_width(); x++) {
                const i = y * rs + x * n;
                const [pr, pg, pbl] = [px[i], px[i + 1], px[i + 2]];
                const mx = Math.max(pr, pg, pbl), mn = Math.min(pr, pg, pbl);
                const sat = mx === 0 ? 0 : (mx - mn) / mx;
                const w = sat * sat * (mx / 255) + 0.02;
                r += pr * w; g += pg * w; b += pbl * w; wsum += w;
            }
        }
        [r, g, b] = [r / wsum, g / wsum, b / wsum];
        const mx = Math.max(r, g, b, 1);
        if (mx < 210) {
            const k = 210 / mx;
            [r, g, b] = [r * k, g * k, b * k];
        }
        const c = v => Math.min(255, Math.round(v));
        return `rgb(${c(r)},${c(g)},${c(b)})`;
    } catch {
        return null;
    }
}

// ------------------------------------------------------------ equalizer --
class Bars {
    constructor(count, maxH, scale) {
        maxH *= scale;
        this._rest = 3 * scale;
        this._maxH = maxH;
        this.actor = new St.BoxLayout({
            style_class: 'ci-bars',
            y_align: Clutter.ActorAlign.CENTER,
            height: maxH,
        });
        this._bars = [];
        for (let i = 0; i < count; i++) {
            const bar = new St.Widget({
                style_class: 'ci-bar',
                y_align: Clutter.ActorAlign.CENTER,
                height: this._rest,
            });
            this._bars.push(bar);
            this.actor.add_child(bar);
        }
    }

    setColor(css) {
        for (const b of this._bars)
            b.set_style(css ? `background-color: ${css};` : null);
    }

    tick(playing) {
        if (!St.Settings.get().enable_animations) {
            // still bars, uneven while something plays
            this._bars.forEach((b, i) => {
                b.height = Math.round(playing ? this._maxH * [0.5, 0.9, 0.65, 0.8, 0.45][i] : this._rest);
            });
            return;
        }
        for (const b of this._bars) {
            const h = playing ? this._rest + Math.random() * (this._maxH - this._rest) : this._rest;
            b.ease({height: Math.round(h), duration: 300, mode: Clutter.AnimationMode.EASE_IN_OUT_SINE});
        }
    }
}

// ------------------------------------------------------------- the pill --
export const Island = GObject.registerClass({
    Signals: {'rebuild': {}}, // the sizes it was built with don't fit any more
},
class Island extends St.Widget {
    _init(cacheDir) {
        super._init({
            style_class: 'ci-island',
            reactive: true,
            track_hover: true,
            clip_to_allocation: true,
        });

        // No Shell.BlurEffect here: on GNOME 46 it blurs the full rectangle and
        // ignores border-radius, which showed up as square corners behind the pill.

        this._cacheDir = cacheDir;
        this._below = CONFIG.POSITION !== 'beside-clock' && CONFIG.POSITION !== 'replace-clock';
        this._beside = CONFIG.POSITION === 'beside-clock';
        this._replace = CONFIG.POSITION === 'replace-clock';
        // On a 200 % screen St doubles the style sheet's sizes and icons, not the ones set here.
        this._scale = St.ThemeContext.get_for_stage(global.stage).scale_factor;
        this._H = this._below // in the style sheet's pixels, like every size in the views
            ? Math.max(16, CONFIG.PILL_HEIGHT || 0)
            : Math.max(24, (Main.panel.height || 32) / this._scale - 2 * CONFIG.TOP_GAP);
        this._ids = new Set();
        this._current = null;
        this._target = null;
        this._player = null;
        this._expanded = false;
        this._activity = null;
        this._notifQueue = [];
        this._watched = new Set(); // notifications followed for changes
        this._changed = new Map(); // of those, changed since the last look → has new text
        this._later = null; // what a prompt kept from showing
        this._burst = 0; // notifications in the current run, shown as "· 3 NEW"
        this._artUrl = null;
        this._cancellable = new Gio.Cancellable();
        this._soup = new Soup.Session({timeout: 10});
        this._ifaceSettings = new Gio.Settings({schema_id: 'org.gnome.desktop.interface'});
        // 'show-banners' here is the global switch that Do Not Disturb turns off
        this._notifSettings = new Gio.Settings({schema_id: 'org.gnome.desktop.notifications'});

        this._views = {
            idle: this._buildIdle(),
            compact: this._buildCompact(),
            expanded: this._buildExpanded(),
            osd: this._buildOsd(),
            transfer: this._buildTransfer(),
            transfercard: this._buildTransferCard(),
            status: this._buildStatus(),
            notif: this._buildNotif(),
            charge: this._buildCharge(),
            link: this._buildLink(),
            privacy: this._buildPrivacy(),
            hotspot: this._buildHotspot(),
        };
        for (const v of Object.values(this._views)) {
            v.opacity = 0;
            v.hide();
            v.set_pivot_point(0.5, 0.5);
            this.add_child(v);
        }

        // a transfer that goes on underneath whatever is showing
        this._under = new St.Widget({style_class: 'ci-under', visible: false});
        this.add_child(this._under);

        // clock
        this._clock = new GnomeDesktop.WallClock();
        this._clock.connectObject('notify::clock', () => this._updateClock(), this);
        this._updateClock();

        // the real clock stays in the panel (so its calendar menu still
        // anchors there); replace-clock hides it under the island
        this._dateMenu = Main.panel.statusArea.dateMenu;
        if (this._replace)
            this._dateMenu.container.opacity = 0;
        // beside-clock follows the clock as its width changes (e.g. 9:59 → 10:00)
        if (this._beside) {
            this._dateMenu.container.connectObject('notify::allocation',
                () => this._queueRelayout(), this);
        }
        this._dateMenu.container.connectObject('destroy', () => (this._dateMenu = null), this);
        this._dateMenu.menu.connectObject('open-state-changed', (_m, open) => {
            if (open)
                this._setExpanded(false);
        }, this);

        this._setupInput();
        this._setupKeyboard();
        this._setupOsd();
        this._setupNotifications();
        this._setupBattery();
        this._setupBluetooth();
        this._setupDnd();
        this._setupClipboard();
        this._setupPrivacy();
        this._mpris = new MprisWatcher(() => this._onPlayersChanged(), {
            allowed: CONFIG.MEDIA_PLAYERS,
            hideVideos: CONFIG.HIDE_VIDEOS,
        });

        St.ThemeContext.get_for_stage(global.stage).connectObject('notify::scale-factor',
            () => this.emit('rebuild'), this);
        Main.layoutManager.connectObject('monitors-changed', () => {
            if (this.width)
                this._applySize(this.width, this.height);
        }, this);

        this.connect('destroy', () => this._onDestroy());
    }

    // call once the island is on stage (needs theme nodes to measure)
    start() {
        this._render();
        // Questions asked while there was no island (locked screen, a setting that
        // rebuilds it) are still waiting for an answer.
        for (const source of Main.messageTray.getSources()) {
            for (const n of [...source.notifications]) {
                if (isPrompt(n) && !closedPrompts.has(n))
                    this._onNotification(n);
            }
        }
    }

    // ---------------------------------------------------------- helpers --
    _px(n) {
        return Math.round(n * this._scale);
    }

    _after(ms, fn) {
        const id = GLib.timeout_add(GLib.PRIORITY_DEFAULT, ms, () => {
            this._ids.delete(id);
            fn();
            return GLib.SOURCE_REMOVE;
        });
        this._ids.add(id);
        return id;
    }

    _cancel(id) {
        if (id && this._ids.has(id)) {
            GLib.source_remove(id);
            this._ids.delete(id);
        }
        return 0;
    }

    _label(styleClass, props = {}) {
        const l = new St.Label({style_class: styleClass, y_align: Clutter.ActorAlign.CENTER, ...props});
        l.clutter_text.ellipsize = Pango.EllipsizeMode.END;
        return l;
    }

    // a label that wraps onto several lines instead of cutting the text off with "…"
    _wrapLabel(styleClass) {
        const l = new St.Label({style_class: styleClass, y_align: Clutter.ActorAlign.CENTER, x_expand: true});
        const t = l.clutter_text;
        t.line_wrap = true;
        t.line_wrap_mode = Pango.WrapMode.WORD_CHAR;
        // St.Label ellipsizes by default. Wrap + ellipsize lets Clutter squeeze the
        // label to its first line ("…") while the pill is still sized for every
        // line, so long (phone) notifications showed half the text over empty space.
        t.ellipsize = Pango.EllipsizeMode.NONE;
        return l;
    }

    _art(size, big) {
        const bin = new St.Bin({
            style_class: big ? 'ci-art ci-art-big' : 'ci-art',
            width: this._px(size),
            height: this._px(size),
            y_align: Clutter.ActorAlign.CENTER,
            child: new St.Icon({
                icon_name: 'audio-x-generic-symbolic',
                icon_size: Math.round(size * 0.5),
            }),
        });
        return bin;
    }

    // ------------------------------------------------------------ views --
    _buildIdle() {
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H), style: 'padding: 0 18px;'});
        this._idleClock = this._label('ci-clock');
        v.add_child(this._idleClock);
        if (!this._replace) {
            // the panel already shows the time: idle is an empty pill, like iPhone
            this._idleClock.hide();
            // 0 = round dot (pill height); higher values grow the idle island
            v.width = this._px(CONFIG.IDLE_WIDTH > 0 ? CONFIG.IDLE_WIDTH : this._H);
            if (CONFIG.IDLE_WIDTH <= 0)
                v.style = 'padding: 0;';
        }
        return v;
    }

    _buildCompact() {
        const H = this._H;
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(H), style: 'padding: 0 10px 0 4px; spacing: 14px;'});
        this._artSmall = this._art(H - 8, false);
        this._compactClock = this._label('ci-clock', {x_expand: true, x_align: Clutter.ActorAlign.CENTER});
        this._barsSmall = new Bars(4, Math.round(H * 0.55), this._scale);
        v.add_child(this._artSmall);
        v.add_child(this._compactClock);
        v.add_child(this._barsSmall.actor);
        if (this._beside) {
            // the date & time is right next to the pill: don't show it twice
            this._compactClock.hide();
        }
        return v;
    }

    _buildExpanded() {
        const v = new St.BoxLayout({
            style_class: 'ci-view', vertical: true,
            style: 'padding: 16px 20px 12px 20px; spacing: 12px;',
        });

        // header: art + text + bars
        const top = new St.BoxLayout({style: 'spacing: 14px;'});
        this._artBig = this._art(64, true);
        const text = new St.BoxLayout({vertical: true, x_expand: true, y_align: Clutter.ActorAlign.CENTER});
        this._playerName = this._label('ci-player-name');
        this._title = this._label('ci-title');
        this._artist = this._label('ci-artist');
        text.add_child(this._playerName);
        text.add_child(this._title);
        text.add_child(this._artist);
        this._barsBig = new Bars(5, 24, this._scale);
        top.add_child(this._artBig);
        top.add_child(text);
        top.add_child(this._barsBig.actor);

        // progress
        const prog = new St.BoxLayout({style: 'spacing: 10px;'});
        // fixed widths, set by _fitExpanded(): resizing the fill from an allocation
        // handler would force a second layout pass every frame
        this._trackW = this._px(80);
        this._elapsed = this._label('ci-time');
        this._remaining = this._label('ci-time', {x_align: Clutter.ActorAlign.END});
        this._remainingBox = new St.Bin({child: this._remaining});
        this._track = new St.Widget({style_class: 'ci-track', width: this._trackW, y_align: Clutter.ActorAlign.CENTER});
        this._fill = new St.Widget({style_class: 'ci-fill', width: 0});
        this._track.add_child(this._fill);
        prog.add_child(this._elapsed);
        prog.add_child(this._track);
        prog.add_child(this._remainingBox);

        // controls
        const ctl = new St.BoxLayout({style_class: 'ci-controls', x_align: Clutter.ActorAlign.CENTER});
        this._controls = ctl;
        const mk = (icon, size, name, cb) => {
            const b = new St.Button({
                style_class: 'ci-btn', can_focus: true, accessible_name: name,
                child: new St.Icon({icon_name: icon, icon_size: size}),
            });
            b.connect('clicked', () => {
                cb();
                return Clutter.EVENT_STOP;
            });
            ctl.add_child(b);
            return b;
        };
        this._prevBtn = mk('media-skip-backward-symbolic', 20, 'Previous', () => this._player?.previous());
        this._playBtn = mk('media-playback-start-symbolic', 28, 'Play', () => this._player?.playPause());
        this._nextBtn = mk('media-skip-forward-symbolic', 20, 'Next', () => this._player?.next());

        v.add_child(top);
        v.add_child(prog);
        v.add_child(ctl);
        return v;
    }

    _buildOsd() {
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H + 8), style: 'padding: 0 16px; spacing: 12px;'});
        this._osdIcon = new St.Icon({icon_size: 16, y_align: Clutter.ActorAlign.CENTER});
        this._osdLabel = this._label('ci-osd-label');
        this._osdLabel.set_style('max-width: 320px;');
        this._osdTrack = new St.Widget({
            style_class: 'ci-track', width: this._px(CONFIG.OSD_TRACK_WIDTH),
            y_align: Clutter.ActorAlign.CENTER,
        });
        this._osdFill = new St.Widget({style_class: 'ci-fill', width: 0});
        this._osdTrack.add_child(this._osdFill);
        this._osdPercent = this._label('ci-percent', {x_align: Clutter.ActorAlign.END});
        this._osdPercent.clutter_text.line_alignment = Pango.Alignment.RIGHT;
        v.add_child(this._osdIcon);
        v.add_child(this._osdLabel);
        v.add_child(this._osdTrack);
        v.add_child(this._osdPercent);
        return v;
    }

    _buildNotif() {
        const gap = Math.max(0, CONFIG.NOTIF_GAP | 0);
        const v = new St.BoxLayout({
            style_class: 'ci-view',
            style: `padding: ${14 + gap}px ${18 + gap}px;`, vertical: true,
        });
        const top = new St.BoxLayout({style: 'spacing: 14px;'});
        // A horizontal box asks for its height before it knows its width, so a title that
        // wraps was placed as if it were one line: space above it, none below.
        v.request_mode = top.request_mode = Clutter.RequestMode.HEIGHT_FOR_WIDTH;
        // Sender's picture with the app's icon on its corner (or just the app icon).
        this._notifIcon = new St.Icon({icon_size: 40});
        this._notifBadge = new St.Icon({style_class: 'ci-notif-badge', icon_size: 16, visible: false});
        const iconBox = new St.Widget({
            width: this._px(46), height: this._px(46), y_align: Clutter.ActorAlign.START,
            layout_manager: new Clutter.BinLayout(),
        });
        iconBox.add_child(this._notifIcon);
        this._notifIcon.set({x_align: Clutter.ActorAlign.START, y_align: Clutter.ActorAlign.START});
        iconBox.add_child(this._notifBadge);
        this._notifBadge.set({x_align: Clutter.ActorAlign.END, y_align: Clutter.ActorAlign.END});
        // Centred by the stretching space above and below. ActorAlign.CENTER would centre
        // the height the text has before it wraps.
        const text = new St.BoxLayout({vertical: true, x_expand: true});
        text.add_child(new St.Widget({y_expand: true}));
        this._notifApp = this._label('ci-notif-app');
        this._notifTitle = this._wrapLabel('ci-notif-title');
        this._notifBody = this._wrapLabel('ci-notif-body');
        text.add_child(this._notifApp);
        text.add_child(this._notifTitle);
        text.add_child(this._notifBody);
        // a link found in the notification, as a button that opens it
        this._notifLinkLabel = this._label('ci-link-label');
        this._notifLink = new St.Button({
            style_class: 'ci-link', x_align: Clutter.ActorAlign.START, can_focus: true,
            child: this._linkChip(this._notifLinkLabel),
        });
        this._notifLink.connect('clicked', () => {
            if (this._notifUrl)
                this._openUri(this._notifUrl);
            this._endActivity();
        });
        text.add_child(this._notifLink);
        text.add_child(new St.Widget({y_expand: true}));
        // the notification's own buttons ("Reply", "Mark as read", "Snooze"…)
        v.accessible_role = Atk.Role.NOTIFICATION; // read out when it appears
        this._notifActions = new St.BoxLayout({style_class: 'ci-notif-actions', vertical: true, visible: false});
        top.add_child(iconBox);
        top.add_child(text);
        const close = this._closeButton();
        this._notifClose = close;
        close.y_align = Clutter.ActorAlign.START;
        top.add_child(close);
        v.add_child(top);
        v.add_child(this._notifActions); // below it all, so they have the whole width
        return v;
    }

    _linkChip(label) {
        const box = new St.BoxLayout({style: 'spacing: 6px;'});
        box.add_child(new St.Icon({icon_name: 'web-browser-symbolic', icon_size: 12, y_align: Clutter.ActorAlign.CENTER}));
        box.add_child(label);
        box.add_child(new St.Icon({icon_name: 'adw-external-link-symbolic', icon_size: 11, y_align: Clutter.ActorAlign.CENTER, style: 'color: #8e8e93;'}));
        return box;
    }

    _buildLink() {
        const v = new St.BoxLayout({
            style_class: 'ci-view',
            style: 'padding: 12px 14px 12px 18px; spacing: 12px;',
        });
        this._linkIcon = new St.Icon({style_class: 'ci-link-icon', icon_size: 22, y_align: Clutter.ActorAlign.CENTER});
        const text = new St.BoxLayout({vertical: true, x_expand: true, y_align: Clutter.ActorAlign.CENTER});
        this._linkKind = this._label('ci-notif-app');
        this._linkText = this._label('ci-link-text');
        text.add_child(this._linkKind);
        text.add_child(this._linkText);
        // suggestion buttons (filled in per copy), then the close button
        this._linkActions = new St.BoxLayout({style: 'spacing: 6px;', y_align: Clutter.ActorAlign.CENTER});
        v.add_child(this._linkIcon);
        v.add_child(text);
        v.add_child(this._linkActions);
        this._linkClose = this._closeButton();
        v.add_child(this._linkClose);
        return v;
    }

    // ✕ in the corner: closes whatever the island is showing
    _closeButton() {
        const b = new St.Button({
            style_class: 'ci-close', can_focus: true, y_align: Clutter.ActorAlign.CENTER,
            accessible_name: 'Close',
            child: new St.Icon({icon_name: 'window-close-symbolic', icon_size: 12}),
        });
        b.connect('clicked', () => {
            if (this._promptShowing())
                closedPrompts.add(this._notification);
            this._endActivity();
        });
        return b;
    }

    _buildCharge() {
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H + 8), style: 'padding: 0 18px; spacing: 10px;'});
        this._chargeIcon = new St.Icon({
            style_class: 'ci-charge-icon', icon_size: 18,
            icon_name: 'battery-full-charging-symbolic', y_align: Clutter.ActorAlign.CENTER,
        });
        this._chargeText = this._label('ci-charge-text', {x_expand: true});
        this._chargePercent = this._label('ci-charge-percent');
        v.add_child(this._chargeIcon);
        v.add_child(this._chargeText);
        v.add_child(this._chargePercent);
        return v;
    }

    _buildPrivacy() {
        // Compact like now-playing: only the active indicators take up room.
        const H = this._H;
        const v = new St.BoxLayout({
            style_class: 'ci-view', height: this._px(H),
            style: 'padding: 0 12px; spacing: 8px;',
        });
        const icon = (name, styleClass) => new St.Icon({
            style_class: styleClass, icon_size: Math.round(H * 0.5),
            icon_name: name, y_align: Clutter.ActorAlign.CENTER,
        });
        this._privacyMic = icon('audio-input-microphone-symbolic', 'ci-privacy-icon ci-privacy-mic');
        this._privacyCam = icon('camera-web-symbolic', 'ci-privacy-icon ci-privacy-cam');
        this._privacyHotspot = icon('network-wireless-hotspot-symbolic', 'ci-hotspot-icon');
        this._privacyCount = this._label('ci-hotspot-value');
        v.add_child(this._privacyMic);
        v.add_child(this._privacyCam);
        v.add_child(this._privacyHotspot);
        v.add_child(this._privacyCount);
        return v;
    }

    _buildHotspot() {
        // Unused: hotspot shares the compact privacy pill. Stub keeps the view map intact.
        return new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H), width: 2});
    }

    // ------------------------------------------------------------ state --
    _desiredView() {
        if (this._activity?.kind === 'transfer')
            return this._expanded ? 'transfercard' : 'transfer';
        if (this._activity)
            return this._activity.kind;
        const p = this._privacy;
        const mic = CONFIG.PRIVACY_INDICATORS && p?.micActive;
        const cam = CONFIG.PRIVACY_INDICATORS && p?.cameraActive;
        const hotspot = CONFIG.HOTSPOT_DEVICES && p?.hotspotOn;
        // Mic, camera and hotspot share one compact music-sized privacy pill.
        if (mic || cam || hotspot)
            return 'privacy';
        if (this._player)
            return this._expanded ? 'expanded' : 'compact';
        return 'idle';
    }

    _sizeOf(kind) {
        const v = this._views[kind];
        const [, w] = v.get_preferred_width(-1);
        const [, h] = v.get_preferred_height(w);
        return [Math.ceil(w), Math.ceil(h)];
    }

    _naturalWidth(actor) {
        const [, width] = actor.get_preferred_width(-1);
        return Math.ceil(width);
    }

    _maxWidth(configured) {
        const monitor = Main.layoutManager.primaryMonitor;
        const width = this._px(configured);
        return Math.max(2, Math.min(width, (monitor?.width ?? width) - this._px(24)));
    }

    _setContentWidth(kind, width, min, max) {
        const upper = this._maxWidth(max);
        this._views[kind].width = Math.round(Math.min(upper, Math.max(Math.min(this._px(min), upper), width)));
    }

    _fitExpanded() {
        const text = Math.max(
            this._naturalWidth(this._playerName),
            this._naturalWidth(this._title),
            this._naturalWidth(this._artist)
        );
        // 44 fits "-59:59"; an hour or more needs more, or it ended in "…"
        const long = (this._player?.length ?? 0) >= 3600e6;
        const time = this._px(long ? 60 : 44);
        this._elapsed.width = this._remainingBox.width = time;
        const sides = this._px(40);
        const header = sides + this._naturalWidth(this._artBig) + this._px(28) + text +
            this._naturalWidth(this._barsBig.actor);
        const progress = sides + 2 * time + this._px(2 * 10 + 80);
        const controls = sides + this._naturalWidth(this._controls);
        const width = Math.max(header, progress, controls);
        this._setContentWidth('expanded', width, 240, CONFIG.EXPANDED_WIDTH);
        this._trackW = Math.max(this._px(80), this._views.expanded.width - sides - 2 * time - this._px(2 * 10));
        this._track.width = this._trackW;
        this._fill.width = Math.min(this._fill.width, this._trackW);
    }

    _fitNotification() {
        const text = Math.max(
            this._naturalWidth(this._notifApp),
            this._naturalWidth(this._notifTitle),
            this._naturalWidth(this._notifBody),
            this._naturalWidth(this._notifLink)
        );
        const beside = this._naturalWidth(this._notifClose) + this._px(46 + 2 * 14);
        const actions = this._notifActions.visible ? this._naturalWidth(this._notifActions) : 0;
        this._setContentWidth('notif', this._notifPadding() + Math.max(beside + text, actions), 220, CONFIG.NOTIF_WIDTH);
    }

    _notifPadding() {
        return this._px(2 * (18 + Math.max(0, CONFIG.NOTIF_GAP | 0)));
    }

    // As many buttons to a line as fit with their whole label; the rest go below.
    _placeActions(buttons) {
        const room = this._maxWidth(CONFIG.NOTIF_WIDTH) - this._notifPadding();
        const gap = this._px(8);
        let row = null, used = 0;
        for (const b of buttons) {
            // measured on the island, where the stylesheet applies
            this._notifActions.add_child(b);
            const width = this._naturalWidth(b);
            b.x_expand = true; // a line of buttons fills the card
            this._notifActions.remove_child(b);
            if (!row || used + gap + width > room) {
                row = new St.BoxLayout({style: 'spacing: 8px;'});
                this._notifActions.add_child(row);
                used = width;
            } else {
                used += gap + width;
            }
            row.add_child(b);
        }
        this._notifActions.visible = buttons.length > 0;
    }

    _fitLink() {
        const text = Math.max(this._naturalWidth(this._linkKind), this._naturalWidth(this._linkText));
        const chrome = this._naturalWidth(this._linkIcon) + this._naturalWidth(this._linkActions) +
            this._naturalWidth(this._linkClose) + this._px(32 + 3 * 12);
        // the buttons keep their whole names, and some of what was copied stays readable
        this._setContentWidth('link', chrome + text, 240,
            Math.max(CONFIG.NOTIF_WIDTH, (chrome + Math.min(text, this._px(110))) / this._scale));
    }

    _render() {
        const kind = this._desiredView();
        if (kind === 'privacy')
            this._fillPrivacy();
        const hide = CONFIG.HIDE_WHEN_IDLE && !this._replace && kind === 'idle';
        if (kind !== this._current)
            this._switchView(kind);
        // hidden = shrink to a dot and fade out; it springs back open from there
        const [w, h] = hide ? [2, 2] : this._sizeOf(kind);
        this._setShown(!hide);
        this._morphTo(w, h);
        this._placeUnder();
        this._updateLoops();
    }

    _fillPrivacy() {
        const mic = !!(CONFIG.PRIVACY_INDICATORS && this._privacy?.micActive);
        const cam = !!(CONFIG.PRIVACY_INDICATORS && this._privacy?.cameraActive);
        const hotspot = !!(CONFIG.HOTSPOT_DEVICES && this._privacy?.hotspotOn);
        const n = this._privacy?.hotspotClients ?? 0;
        this._privacyMic.visible = mic;
        this._privacyCam.visible = cam;
        this._privacyHotspot.visible = hotspot;
        this._privacyCount.visible = hotspot && n > 0;
        this._privacyCount.text = hotspot && n > 0 ? String(n) : '';
    }

    _setShown(on) {
        if (this._shown === on)
            return;
        const first = this._shown === undefined;
        this._shown = on;
        this.reactive = on; // no hover/clicks on the hidden dot
        // Drop a stale hover so a later notification can still auto-dismiss.
        if (!on)
            this.hover = false;
        this.remove_transition('opacity');
        if (first) {
            this.opacity = on ? 255 : 0;
            return;
        }
        this.ease({
            opacity: on ? 255 : 0,
            duration: on ? 120 : 360,
            mode: Clutter.AnimationMode.EASE_OUT_QUAD,
        });
    }

    _switchView(kind) {
        const old = this._current ? this._views[this._current] : null;
        const neu = this._views[kind];
        this._current = kind;
        if (this._grab && this._grabView !== kind)
            this._releaseKeys();

        if (old) {
            old.remove_all_transitions();
            old.ease({
                opacity: 0, scale_x: 0.9, scale_y: 0.9,
                duration: 140, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
                onComplete: () => {
                    if (this._views[this._current] !== old)
                        old.hide();
                },
            });
        }
        neu.remove_all_transitions();
        neu.show();
        neu.opacity = 0;
        neu.set_scale(0.9, 0.9);
        neu.ease({
            opacity: 255, scale_x: 1, scale_y: 1,
            delay: old ? 110 : 0,
            duration: 280, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
        });
        this._layoutViews();
    }

    _morphTo(w, h) {
        if (this._target && this._target[0] === w && this._target[1] === h)
            return;
        this._target = [w, h];

        const from = this._motion?.at() ?? [this.width, 0, this.height, 0];
        this._timeline?.stop();
        this._timeline = null;
        this._motion = null;
        if (!this.width || !this.height || !this._animated()) {
            this._applySize(w, h);
            return;
        }
        const [fw, vw, fh, vh] = from;
        const bounce = w * h > fw * fh;
        const tl = new Clutter.Timeline({actor: Main.layoutManager.uiGroup, duration: CONFIG.SPRING_MS});
        const at = () => {
            const t = tl.get_progress();
            return [...springAt(fw, vw, w, t, bounce), ...springAt(fh, vh, h, t, bounce)];
        };
        tl.connect('new-frame', () => {
            const [nw, , nh] = at();
            this._applySize(nw, nh);
        });
        tl.connect('completed', () => {
            if (this._timeline !== tl)
                return;
            this._timeline = null;
            this._motion = null;
            this._applySize(w, h);
        });
        this._timeline = tl;
        this._motion = {at};
        tl.start();
    }

    // GNOME's "Reduce animation" setting
    _animated() {
        return St.Settings.get().enable_animations;
    }

    _applySize(w, h) {
        w = Math.max(2, Math.round(w));
        h = Math.max(2, Math.round(h));
        this.set_size(w, h);
        this.set_style(`border-radius: ${Math.round(Math.min(h / this._scale / 2, CONFIG.MAX_RADIUS))}px;`);
        const mon = Main.layoutManager.primaryMonitor;
        if (mon)
            this.set_position(this._left(mon, w), this._top(mon));
        this._layoutViews();
        this._placeUnder();
    }

    _placeUnder() {
        const on = this._underway !== undefined && this._shown && !this._current?.startsWith('transfer');
        this._under.visible = on;
        if (!on)
            return;
        const round = Math.min(this.height / 2, this._px(CONFIG.MAX_RADIUS));
        this._under.set_size(Math.max(2, Math.round((this.width - 2 * round) * this._underway)), this._px(2));
        this._under.set_position(Math.round(round), this.height - this._px(3));
    }

    // re-place without resizing (clock moved, or side/gap setting changed)
    relayout() {
        if (this.width)
            this._applySize(this.width, this.height);
    }

    _queueRelayout() {
        if (this._relayoutId)
            return;
        // not from inside the panel's allocation pass
        this._relayoutId = GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, () => {
            this._relayoutId = 0;
            this.relayout();
            return GLib.SOURCE_REMOVE;
        });
    }

    _left(mon, w) {
        const centred = Math.round(mon.x + (mon.width - w) / 2);
        const clock = this._dateMenu?.container;
        if (!this._beside || !clock?.mapped)
            return centred;
        const [cx] = clock.get_transformed_position();
        const [cw] = clock.get_transformed_size();
        if (!cw)
            return centred;
        // grow outward from the clock's edge
        const x = CONFIG.CLOCK_SIDE === 'left'
            ? cx - this._px(CONFIG.BESIDE_GAP) - w
            : cx + cw + this._px(CONFIG.BESIDE_GAP);
        return Math.round(Math.max(mon.x, Math.min(x, mon.x + mon.width - w)));
    }

    _top(mon) {
        const panel = this._below && !this._overFullscreen ? (Main.panel.height || 0) : 0;
        return mon.y + panel + this._px(CONFIG.TOP_GAP);
    }

    // views keep their natural size and stay centred; the pill clips them,
    // so content "reveals" as the pill springs open
    _layoutViews() {
        for (const [kind, v] of Object.entries(this._views)) {
            if (!v.visible)
                continue;
            const [vw, vh] = this._sizeOf(kind);
            v.set_position(Math.round((this.width - vw) / 2), Math.round((this.height - vh) / 2));
        }
    }

    _setExpanded(on) {
        on = on && (!!this._player || this._activity?.kind === 'transfer');
        if (on === this._expanded)
            return;
        this._expanded = on;
        this._render();
        if (on)
            this._pollPosition();
    }

    _showActivity(kind, ms, sticky = false) {
        // A question on screen keeps the island; the latest other thing shows after it.
        if (kind !== 'notif' && this._promptShowing()) {
            this._later = {kind, ms, at: GLib.get_monotonic_time() / 1000};
            return;
        }
        if (kind !== 'notif' && this._activity?.kind === 'notif' && this._notification && !this._notifGone)
            this._queueNotification(this._notification); // show it again afterwards
        this._activityTimer = this._cancel(this._activityTimer);
        this._activity = {kind, sticky};
        const expire = () => {
            // Keep a notification only while the pointer is really on a
            // visible island. After hide-when-idle, Clutter can leave
            // `hover` stuck true on the 2×2 dot and the pill would never
            // go away — require shown + hover, and cap the extension.
            if (kind === 'notif' && this.hover && this._shown) {
                this._notifHold = (this._notifHold ?? 0) + 1;
                if (this._notifHold < 15) { // ~12s extra max while hovering
                    this._activityTimer = this._after(800, expire);
                    return;
                }
            }
            this._notifHold = 0;
            this._activityTimer = 0;
            this._activity = null;
            this._notification = null;
            this._updateOverFullscreen();
            try {
                this._render();
            } catch (e) {
                console.warn(`[custom-island] expire render: ${e.message}`);
            }
            try {
                this._nextNotification();
            } catch (e) {
                console.warn(`[custom-island] next notification: ${e.message}`);
            }
        };
        this._notifHold = 0;
        this._activityExpire = expire;
        // A live activity stays at least LIVE_MS but never less than it asked for:
        // a call's Accept / Decline prompt (60 s) used to close after 4.5 s.
        // Withdrawing the notification still ends it early (see _presentNotification).
        // ms = 0: no time limit (a prompt).
        if (ms > 0)
            this._activityTimer = this._after(sticky ? Math.max(ms, CONFIG.LIVE_MS) : ms, expire);
        this._updateOverFullscreen();
        this._render();
    }

    _promptShowing() {
        return this._activity?.kind === 'notif' && !!this._notification && this._notifPrompt && !this._notifGone;
    }

    // The island hides behind fullscreen apps, except while a prompt needs an answer.
    _updateOverFullscreen() {
        const over = this._promptShowing() && this._isFullscreen();
        if (over === !!this._overFullscreen)
            return;
        this._overFullscreen = over;
        Main.layoutManager.untrackChrome(this);
        Main.layoutManager.trackChrome(this, {affectsInputRegion: true, trackFullscreen: !over});
        if (over) {
            disableUnredirect(); // or the app is drawn straight to the screen, over the island
            this.show();
        } else {
            enableUnredirect();
        }
        this.relayout();
    }

    // Close what's showing sooner (another notification is waiting).
    _shortenActivity(ms) {
        if (!this._activity || !this._activityExpire || this._promptShowing())
            return;
        this._activityTimer = this._cancel(this._activityTimer);
        this._activityTimer = this._after(Math.max(0, ms), this._activityExpire);
    }

    // `pause`: let the island fold away before the next waiting notification grows out.
    _endActivity(pause = 0) {
        this._activityTimer = this._cancel(this._activityTimer);
        this._activity = null;
        this._notification = null;
        this._updateOverFullscreen();
        this._render();
        this._nextTimer = this._cancel(this._nextTimer);
        if (pause > 0) {
            this._nextTimer = this._after(pause, () => {
                this._nextTimer = 0;
                this._nextNotification();
            });
        } else {
            this._nextNotification();
        }
    }

    // equalizer + progress loops only run while visible & playing
    _updateLoops() {
        const playing = this._player?.status === 'Playing';
        const bars = this._current === 'compact' ? this._barsSmall
            : this._current === 'expanded' ? this._barsBig : null;

        if (playing && bars) {
            this._activeBars = bars;
            if (!this._tickId) {
                this._tickId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 320, () => {
                    this._activeBars?.tick(true);
                    return GLib.SOURCE_CONTINUE;
                });
            }
        } else if (this._tickId) {
            GLib.source_remove(this._tickId);
            this._tickId = 0;
            this._barsSmall.tick(false);
            this._barsBig.tick(false);
        }

        const wantPos = this._current === 'expanded' && playing;
        if (wantPos && !this._posId) {
            this._posId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1000, () => {
                this._pollPosition();
                return GLib.SOURCE_CONTINUE;
            });
        } else if (!wantPos && this._posId) {
            GLib.source_remove(this._posId);
            this._posId = 0;
        }
    }

    // ------------------------------------------------------------ input --
    _setupInput() {
        this.connect('notify::hover', () => {
            this._hoverTimer = this._cancel(this._hoverTimer);
            const want = this.hover;
            this._hoverTimer = this._after(
                want ? CONFIG.HOVER_EXPAND_MS : CONFIG.HOVER_COLLAPSE_MS,
                () => {
                    this._hoverTimer = 0;
                    if (!this._dateMenu?.menu.isOpen)
                        this._setExpanded(want);
                });
        });

        this.connect('button-release-event', (_a, event) => {
            const button = event.get_button();
            switch (this._current) {
            case 'idle':
                this._dateMenu?.menu.toggle();
                break;
            case 'compact':
                if (button === 1)
                    this._setExpanded(true);
                else
                    this._player?.playPause();
                break;
            case 'expanded':
                if (button === 1) {
                    this._player?.raise();
                    this._setExpanded(false);
                } else {
                    this._player?.playPause();
                }
                break;
            case 'link':
                this._openCopied();
                break;
            case 'notif':
                // Click opens the activity (the full card with its buttons);
                // a click on the open card goes to the app. Right-click: controls.
                if (this._notifPrompt)
                    break; // answer with its buttons, not by clicking the text
                if (button === 3 || !this._notifExpanded)
                    this._expandNotification();
                else
                    this._openNotification();
                break;
            default:
                this._endActivity();
            }
            return Clutter.EVENT_STOP;
        });

        this.connect('scroll-event', (_a, event) => {
            // Scrolling over a notification moves on to the next waiting one.
            if (this._promptShowing())
                return Clutter.EVENT_STOP; // needs an answer
            if (this._activity?.kind === 'notif' && this._notifQueue.length) {
                const now = GLib.get_monotonic_time() / 1000;
                if (now - (this._lastNotifScroll ?? 0) > 400) {
                    this._lastNotifScroll = now;
                    this._endActivity();
                }
                return Clutter.EVENT_STOP;
            }
            if (!this._player || this._activity)
                return Clutter.EVENT_PROPAGATE;
            const dir = event.get_scroll_direction();
            if (dir === Clutter.ScrollDirection.UP || dir === Clutter.ScrollDirection.LEFT)
                this._player.previous();
            else if (dir === Clutter.ScrollDirection.DOWN || dir === Clutter.ScrollDirection.RIGHT)
                this._player.next();
            return Clutter.EVENT_STOP;
        });
    }

    // --------------------------------------------------------- keyboard --
    // GNOME's shortcut for the notification on screen (Super+N) and Ctrl+Alt+Tab lead
    // to the island's buttons; Tab and Enter work there, Escape goes back.
    _setupKeyboard() {
        Main.ctrlAltTabManager.addGroup(this, 'Island', 'preferences-system-notifications-symbolic',
            {sortGroup: CtrlAltTab.SortGroup.TOP, focusCallback: () => this._focusByKey()});
        this._setKey(() => this._focusByKey());
        this.connect('key-press-event', (_a, event) => {
            if (!this._grab)
                return Clutter.EVENT_PROPAGATE;
            if (event.get_key_symbol() === Clutter.KEY_Escape) {
                this._releaseKeys();
                return Clutter.EVENT_STOP;
            }
            return global.focus_manager.navigate_from_event(event)
                ? Clutter.EVENT_STOP : Clutter.EVENT_PROPAGATE;
        });
    }

    _setKey(run) {
        Main.wm.setCustomKeybindingHandler('focus-active-notification',
            Shell.ActionMode.NORMAL | Shell.ActionMode.OVERVIEW, run);
    }

    _focusByKey() {
        if (!this._shown || !this.visible || this._grab)
            return;
        if (this._current === 'notif' && !this._notifExpanded)
            this._expandNotification();
        else if (this._current === 'compact')
            this._setExpanded(true);
        const view = this._views[this._current];
        this._grab = Main.pushModal(this, {actionMode: Shell.ActionMode.POPUP});
        this._grabView = this._current;
        if (!view.navigate_focus(null, St.DirectionType.TAB_FORWARD, false))
            this._releaseKeys(); // nothing to press here
    }

    _releaseKeys() {
        if (!this._grab)
            return;
        const grab = this._grab;
        this._grab = null;
        Main.popModal(grab);
        if (this._grabView === 'expanded' && !this.hover)
            this._setExpanded(false);
    }

    // ------------------------------------------------------------ clock --
    _updateClock() {
        this._idleClock.text = this._clock.clock;
        const fmt = this._ifaceSettings.get_string('clock-format') === '24h' ? '%H:%M' : '%l:%M';
        this._compactClock.text = GLib.DateTime.new_now_local().format(fmt).trim();
        if (this._current === 'idle' || this._current === 'compact')
            this._render();
    }

    // ------------------------------------------------------------ media --
    _onPlayersChanged() {
        const p = this._mpris.active;
        this._player = p;
        if (!p) {
            this._expanded = false;
            this._render();
            return;
        }
        this._playerName.text = (p.identity || '').toUpperCase();
        this._title.text = p.title;
        this._artist.text = p.artist;
        this._playBtn.child.icon_name = p.status === 'Playing'
            ? 'media-playback-pause-symbolic' : 'media-playback-start-symbolic';
        this._playBtn.accessible_name = p.status === 'Playing' ? 'Pause' : 'Play';
        this._views.compact.accessible_name = [p.title, p.artist].filter(Boolean).join(', ');
        this._prevBtn.reactive = p.canGoPrevious;
        this._prevBtn.opacity = p.canGoPrevious ? 255 : 90;
        this._nextBtn.reactive = p.canGoNext;
        this._nextBtn.opacity = p.canGoNext ? 255 : 90;
        this._fitExpanded();
        this._loadArt(p.artUrl);
        if (!p.length)
            this._setProgress(0, 0);
        this._render();
    }

    _pollPosition() {
        const p = this._player;
        if (!p)
            return;
        p.getPosition(pos => {
            if (p === this._player && pos !== null)
                this._setProgress(pos, p.length);
        });
    }

    _setProgress(pos, len) {
        const frac = len > 0 ? Math.min(1, Math.max(0, pos / len)) : 0;
        this._fill.ease({
            width: Math.round(this._trackW * frac),
            duration: 250, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
        });
        this._elapsed.text = fmtTime(pos);
        this._remaining.text = len > 0 ? `-${fmtTime(len - pos)}` : '';
    }

    _loadArt(url) {
        if (url === this._artUrl)
            return;
        this._artUrl = url;
        if (!url) {
            this._applyArt(null);
            return;
        }
        if (url.startsWith('file://')) {
            this._applyArt(url);
            return;
        }
        // data: or other URLs we can't load: show the placeholder, not the last song's art
        if (!/^https?:\/\//.test(url)) {
            this._applyArt(null);
            return;
        }

        const name = GLib.compute_checksum_for_string(GLib.ChecksumType.MD5, url, -1);
        const file = Gio.File.new_for_path(GLib.build_filenamev([this._cacheDir, name]));
        if (file.query_exists(null)) {
            this._applyArt(file.get_uri());
            return;
        }
        const msg = Soup.Message.new('GET', url);
        if (!msg)
            return;
        this._soup.send_and_read_async(msg, GLib.PRIORITY_DEFAULT, this._cancellable, (s, res) => {
            try {
                const bytes = s.send_and_read_finish(res);
                if (msg.get_status() !== Soup.Status.OK)
                    throw new Error(`HTTP ${msg.get_status()}`);
                GLib.mkdir_with_parents(this._cacheDir, 0o755);
                file.replace_contents(bytes.toArray(), null, false,
                    Gio.FileCreateFlags.REPLACE_DESTINATION, null);
                if (this._artUrl === url)
                    this._applyArt(file.get_uri());
            } catch (e) {
                if (e.matches?.(Gio.IOErrorEnum, Gio.IOErrorEnum.CANCELLED))
                    return;
                console.warn(`[custom-island] art: ${e.message}`);
                if (this._artUrl === url)
                    this._applyArt(null); // not the last song's cover
            }
        });
    }

    _applyArt(uri) {
        const css = uri ? `background-image: url("${uri.replace(/"/g, '%22')}");` : null;
        for (const art of [this._artSmall, this._artBig]) {
            art.set_style(css);
            art.child.visible = !uri;
        }
        const accent = uri ? accentFromImage(Gio.File.new_for_uri(uri).get_path()) : null;
        this._barsSmall.setColor(accent);
        this._barsBig.setColor(accent);
        this._fill.set_style(accent ? `background-color: ${accent};` : null);
    }

    // -------------------------------------------- volume / brightness OSD --
    _setupOsd() {
        const mgr = Main.osdWindowManager;
        this._osdMgr = mgr;
        this._osdPatched = [];
        if (!CONFIG.SUPPRESS_GNOME_OSD)
            return;

        // GNOME 46: show(monitor, icon, label, level, max)
        // GNOME 47+: showAll(icon, label, level, max), showOne(monitor, ...)
        const patch = (name, argOffset) => {
            if (typeof mgr[name] !== 'function')
                return;
            const orig = mgr[name];
            const island = this;
            mgr[name] = function (...args) {
                const [icon, label, level, maxLevel] = args.slice(argOffset);
                // the island is hidden in fullscreen, or busy with a question: GNOME shows it
                if (Main.layoutManager.primaryMonitor?.inFullscreen || island._promptShowing())
                    return orig.apply(this, args);
                island.showOsd(icon, label, level, maxLevel);
                return undefined;
            };
            this._osdPatched.push(name);
        };
        patch('show', 1);
        patch('showAll', 0);
        patch('showOne', 1);
    }

    // ------------------------------------------------------------ status --
    // A short status, like the phone's: icon · name ············ value
    // (earbuds connected / battery, Do Not Disturb, how you unlocked)
    _buildStatus() {
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H + 8), style: 'padding: 0 16px 0 12px; spacing: 10px;'});
        this._statusIcon = new St.Icon({icon_size: 16, y_align: Clutter.ActorAlign.CENTER});
        this._statusTitle = this._label('ci-osd-label');
        this._statusTitle.set_style('max-width: 260px;');
        this._statusValue = this._label('ci-status-value', {x_expand: true, x_align: Clutter.ActorAlign.END});
        this._statusValue.clutter_text.line_alignment = Pango.Alignment.RIGHT;
        v.add_child(this._statusIcon);
        v.add_child(this._statusTitle);
        v.add_child(new St.Widget({width: this._px(28)})); // breathing room between name and value
        v.add_child(this._statusValue);
        return v;
    }

    showStatus({icon, color = '#ffffff', title, value, valueColor = color, ms = 2600}) {
        this._statusIcon.gicon = icon;
        this._statusIcon.set_style(`color: ${color};`);
        this._statusTitle.text = title;
        this._statusValue.text = value;
        this._statusValue.set_style(`color: ${valueColor};`);
        this._statusTitleShown = title;
        // a notification on screen keeps its turn
        if (this._activity?.kind === 'notif' && !this._promptShowing())
            return;
        this._showActivity('status', ms);
    }

    // What unlocked the computer (extension.js tells us when we come back after the lock screen).
    showUnlocked(method) {
        const fp = method === 'fingerprint';
        this.showStatus({
            icon: Gio.ThemedIcon.new_from_names(fp
                ? ['auth-fingerprint-symbolic', 'fingerprint-detection-symbolic']
                : ['dialog-password-symbolic', 'changes-allow-symbolic']),
            color: '#30d158', title: 'Unlocked', value: fp ? 'Fingerprint' : 'Password', ms: 1800,
        });
    }

    // Earbuds, headphones, speakers, mice and keyboards: not phones or computers
    // (Notify Bridge keeps the phone connected all the time; that's not news).
    _setupBluetooth() {
        this._btSeen = new Map(); // "connected|name" → time, so one connection shows once
        this._btConnectedAt = 0;
        this._btName = null;
        const bus = Gio.DBus.system;
        this._btSub = bus.signal_subscribe('org.bluez', 'org.freedesktop.DBus.Properties', 'PropertiesChanged',
            null, null, Gio.DBusSignalFlags.NONE, (_c, _s, path, _i, _sig, params) => {
                const [iface, changed] = params.deep_unpack();
                if (iface === 'org.bluez.Device1' && 'Connected' in changed)
                    this._onBluetooth(path, changed.Connected.deep_unpack());
                else if (iface === 'org.bluez.Battery1' && 'Percentage' in changed)
                    this._onBtBattery(path, changed.Percentage.deep_unpack());
            });
    }

    _onBluetooth(path, connected) {
        Gio.DBus.system.call('org.bluez', path, 'org.freedesktop.DBus.Properties', 'GetAll',
            new GLib.Variant('(s)', ['org.bluez.Device1']), null, Gio.DBusCallFlags.NONE, 2000, this._cancellable, (c, res) => {
                let props;
                try {
                    props = c.call_finish(res).deep_unpack()[0];
                } catch (e) {
                    return;
                }
                const kind = props.Icon?.deep_unpack() ?? '';
                if (!kind || /phone|computer|network/.test(kind))
                    return;
                const name = props.Alias?.deep_unpack() || props.Name?.deep_unpack() || 'Bluetooth device';
                // the two buds (and each audio profile) connect separately: show it once
                const key = `${connected}|${name}`;
                const now = GLib.get_monotonic_time() / 1000;
                if (now - (this._btSeen.get(key) ?? 0) < 15000)
                    return;
                this._btSeen.set(key, now);
                const audio = /audio|head/.test(kind);
                const icon = themed(audio ? 'audio-headphones-symbolic'
                    : /keyboard/.test(kind) ? 'input-keyboard-symbolic'
                        : /mouse|tablet/.test(kind) ? 'input-mouse-symbolic' : 'bluetooth-active-symbolic');
                if (connected) {
                    this._btConnectedAt = now;
                    this._btName = name;
                    this._btPath = path;
                    this.showStatus({icon, color: '#0a84ff', title: name, value: 'Connected', ms: 2800});
                    // the battery level usually comes a moment later: fill it into the same pill
                    this._after(2500, () => this._readBtBattery(path));
                } else {
                    this.showStatus({icon, color: '#8e8e93', title: name, value: 'Disconnected'});
                }
            });
    }

    _readBtBattery(path) {
        Gio.DBus.system.call('org.bluez', path, 'org.freedesktop.DBus.Properties', 'Get',
            new GLib.Variant('(ss)', ['org.bluez.Battery1', 'Percentage']), null, Gio.DBusCallFlags.NONE, 2000, this._cancellable,
            (c, res) => {
                try {
                    this._onBtBattery(path, c.call_finish(res).deep_unpack()[0].deep_unpack());
                } catch (e) {
                    // no battery reported
                }
            });
    }

    _onBtBattery(path, level) {
        const now = GLib.get_monotonic_time() / 1000;
        // only fill in the pill that's still up; never open a second one
        if (path !== this._btPath || now - this._btConnectedAt > 8000 || this._current !== 'status' ||
            this._statusTitleShown !== this._btName)
            return;
        this._statusValue.text = `${level}%`;
        this._statusValue.set_style(`color: ${level <= 20 ? '#ff453a' : '#30d158'};`);
        this._render();
    }

    _setupDnd() {
        this._notifSettings.connectObject('changed::show-banners', () => {
            const on = !this._notifSettings.get_boolean('show-banners');
            this.showStatus({
                icon: themed(on ? 'notifications-disabled-symbolic' : 'preferences-system-notifications-symbolic'),
                color: on ? '#5e5ce6' : '#8e8e93', title: 'Do Not Disturb', value: on ? 'On' : 'Off',
            });
        }, this);
    }

    // ---------------------------------------------------------- transfer --
    // Files moving between this computer and the phone (Notify Bridge):
    // ↑/↓  To phone · 3 files  [━━━━━━──]  62%  86 Mbit/s
    _buildTransfer() {
        const v = new St.BoxLayout({style_class: 'ci-view', height: this._px(this._H + 8), style: 'padding: 0 16px; spacing: 10px;'});
        this._xferIcon = new St.Icon({icon_size: 16, y_align: Clutter.ActorAlign.CENTER});
        this._xferLabel = this._label('ci-osd-label');
        this._xferLabel.set_style('max-width: 260px;');
        this._xferTrack = new St.Widget({style_class: 'ci-track', width: this._px(110), y_align: Clutter.ActorAlign.CENTER});
        this._xferFill = new St.Widget({style_class: 'ci-fill', width: 0});
        this._xferTrack.add_child(this._xferFill);
        this._xferPercent = this._label('ci-percent', {x_align: Clutter.ActorAlign.END});
        this._xferSpeed = this._label('ci-xfer-speed');
        v.add_child(this._xferIcon);
        v.add_child(this._xferLabel);
        v.add_child(this._xferTrack);
        v.add_child(this._xferPercent);
        v.add_child(this._xferSpeed);
        return v;
    }

    showTransfer(t) {
        const sending = t.direction === 'send';
        const finished = !!t.finished;
        const frac = t.total > 0 ? Math.min(1, t.done / t.total) : 0;
        this._xferIcon.icon_name = finished
            ? (t.failed ? 'dialog-error-symbolic' : 'object-select-symbolic')
            : (sending ? 'go-up-symbolic' : 'go-down-symbolic');
        const peer = t.peer || 'phone';
        const files = t.files > 1 ? ` · ${t.files} files` : '';
        this._xferLabel.text = finished
            ? `${t.failed ? 'Not ' : ''}${sending ? 'Sent' : 'Received'}${files}`
            : `${sending ? 'To' : 'From'} ${peer}${files}`;
        this._xferPercent.text = `${Math.round(frac * 100)}%`;
        this._xferSpeed.text = finished ? '' : (t.speed || '');
        this._xferSpeed.visible = !finished && !!t.speed;
        this._xferFill.set_style(finished && !t.failed ? 'background-color: #30d158;' : t.failed ? 'background-color: #ff453a;' : '');
        this._fillTransferCard(t, frac);
        this._underTimer = this._cancel(this._underTimer);
        this._underway = finished ? undefined : frac;
        if (!finished) {
            this._underTimer = this._after(5000, () => { // no news: it stopped
                this._underTimer = 0;
                this._underway = undefined;
                this._placeUnder();
            });
        }
        this._placeUnder();
        const w = Math.round(this._px(110) * (finished && !t.failed ? 1 : frac));
        if (this._current === 'transfer')
            this._xferFill.ease({width: w, duration: 400, mode: Clutter.AnimationMode.EASE_OUT_QUAD});
        else
            this._xferFill.width = w;
        // a notification on screen keeps its turn; the transfer comes back after it
        if (this._activity && this._activity.kind !== 'transfer' && !finished)
            return;
        this._showActivity('transfer', finished ? 2600 : 5000);
    }

    // Hover over a transfer: what, how much, how fast, how long.
    _buildTransferCard() {
        const v = new St.BoxLayout({
            style_class: 'ci-view', vertical: true, width: this._px(320),
            style: 'padding: 16px 20px 14px 20px; spacing: 10px;',
        });
        const top = new St.BoxLayout({style: 'spacing: 14px;'});
        this._cardIcon = new St.Icon({icon_size: 20});
        this._cardDisc = new St.Bin({
            style_class: 'ci-xfer-disc', width: this._px(40), height: this._px(40),
            y_align: Clutter.ActorAlign.CENTER, child: this._cardIcon,
        });
        const text = new St.BoxLayout({vertical: true, x_expand: true, y_align: Clutter.ActorAlign.CENTER});
        this._cardTitle = this._label('ci-notif-title');
        this._cardSize = this._label('ci-artist');
        text.add_child(this._cardTitle);
        text.add_child(this._cardSize);
        this._cardPercent = this._label('ci-title');
        top.add_child(this._cardDisc);
        top.add_child(text);
        top.add_child(this._cardPercent);
        const track = new St.Widget({style_class: 'ci-track', width: this._px(280)});
        this._cardFill = new St.Widget({style_class: 'ci-fill', width: 0});
        track.add_child(this._cardFill);
        const under = this._cardUnder = new St.BoxLayout();
        this._cardSpeed = this._label('ci-time', {x_expand: true});
        this._cardLeft = this._label('ci-time');
        under.add_child(this._cardSpeed);
        under.add_child(this._cardLeft);
        v.add_child(top);
        v.add_child(track);
        v.add_child(under);
        return v;
    }

    _fillTransferCard(t, frac) {
        const now = GLib.get_monotonic_time() / 1e6;
        const batch = `${t.direction} ${t.peer} ${t.files} ${t.total}`;
        if (batch !== this._xferBatch || t.done < this._xferFrom.done) {
            this._xferBatch = batch;
            this._xferFrom = {at: now, done: t.done};
        }
        const [secs, moved] = [now - this._xferFrom.at, t.done - this._xferFrom.done];
        const left = t.finished || t.paused ? ''
            : fmtLeft(t.seconds_left > 0 ? t.seconds_left : secs > 0.8 && moved > 0 ? (t.total - t.done) * secs / moved : NaN);
        const sending = t.direction === 'send';
        const peer = t.peer || 'phone';
        this._cardIcon.icon_name = this._xferIcon.icon_name;
        this._cardDisc.set_style(`background-color: ${t.failed ? '#ff453a' : t.finished ? '#248a3d' : '#0a84ff'};`);
        this._cardTitle.text = t.finished
            ? `${t.failed ? 'Not ' : ''}${sending ? 'Sent to' : 'Received from'} ${peer}`
            : `${sending ? 'Sending to' : 'Receiving from'} ${peer}`;
        this._cardSize.text = [t.files > 1 ? `${t.files} files` : '1 file',
            t.finished && !t.failed ? fmtSize(t.total) : `${fmtSize(t.done)} of ${fmtSize(t.total)}`].join(' · ');
        this._cardPercent.text = this._xferPercent.text;
        this._cardSpeed.text = t.paused ? 'Paused' : t.finished ? '' : t.speed || '';
        this._cardLeft.text = left;
        this._cardUnder.visible = !t.finished;
        this._cardFill.set_style(t.failed ? 'background-color: #ff453a;' : t.finished ? 'background-color: #30d158;' : '');
        this._cardFill.ease({
            width: Math.round(this._px(280) * (t.finished && !t.failed ? 1 : frac)),
            duration: this._current === 'transfercard' ? 400 : 0, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
        });
    }

    showOsd(icon, label, level, maxLevel) {
        this._osdIcon.gicon = icon ?? themed('audio-volume-high-symbolic');
        const hasLevel = typeof level === 'number' && level >= 0;
        this._osdTrack.visible = hasLevel;
        this._osdPercent.visible = hasLevel;
        this._osdLabel.visible = !hasLevel && !!label;
        this._osdLabel.text = label ?? '';
        if (hasLevel) {
            const max = maxLevel > 0 ? maxLevel : 1;
            const frac = Math.min(1, Math.max(0, level / max));
            this._osdPercent.text = `${Math.round(level * 100)}%`;
            const w = Math.round(this._px(CONFIG.OSD_TRACK_WIDTH) * frac);
            if (this._current === 'osd')
                this._osdFill.ease({width: w, duration: 120, mode: Clutter.AnimationMode.EASE_OUT_QUAD});
            else
                this._osdFill.width = w;
        }
        this._showActivity('osd', CONFIG.OSD_MS);
    }

    // ---------------------------------------------------- notifications --
    _setupNotifications() {
        const tray = Main.messageTray;
        const watch = source => {
            source.connectObject(
                'notification-added', (_s, n) => this._keepPrompts(source, n),
                'notification-request-banner', (_s, n) => this._onNotification(n), this);
        };
        tray.getSources().forEach(watch);
        tray.connectObject('source-added', (_t, s) => watch(s), this);
        // show what queued up while a fullscreen app was in front
        global.display.connectObject('in-fullscreen-changed', () => {
            this._updateOverFullscreen();
            this._nextNotification();
        }, this);
        if (CONFIG.SUPPRESS_GNOME_BANNERS) {
            this._bannersSuppressed = true;
            tray.bannerBlocked = true;
            // GNOME resets bannerBlocked to false whenever a top-bar menu (e.g. the
            // clock/calendar) closes, which brings its banners back. Pin it to true
            // on this instance while the island is running; removed in _onDestroy.
            Object.defineProperty(tray, 'bannerBlocked', {
                configurable: true,
                get: () => true,
                set: () => {},
            });
        }
    }

    // GNOME keeps three notifications per app and throws the oldest away, also when
    // it's a question that wasn't answered. It goes by the order of this list.
    _keepPrompts(source, added) {
        const all = source.notifications;
        if (!Array.isArray(all))
            return;
        const asking = all.filter(n => n !== added && isPrompt(n));
        if (asking.length && asking.length < 3)
            all.push(...asking.map(n => all.splice(all.indexOf(n), 1)[0]));
    }

    _onNotification(n) {
        const prompt = isPrompt(n);
        if (n.acknowledged && !prompt)
            return;
        this._watchUpdates(n);
        if (this._notification === n && this._activity?.kind === 'notif') {
            this._refreshNotification(n);
            return;
        }
        if (n.urgency === Urgency.LOW && !CONFIG.NOTIF_SHOW_LOW_URGENCY)
            return;
        if (n.urgency !== Urgency.CRITICAL) {
            // 'show-banners' is the global switch that Do Not Disturb turns off
            if (CONFIG.NOTIF_RESPECT_DND && !this._notifSettings.get_boolean('show-banners'))
                return;
            if (CONFIG.NOTIF_RESPECT_APP_SETTINGS && !n.source?.policy?.showBanners)
                return;
        }

        // hidden by a fullscreen app: hold it until the island is visible again
        if (this._isFullscreen() && !prompt) {
            this._queueNotification(n);
            return;
        }
        if (n.source === null)
            return;
        const showing = this._activity?.kind === 'notif' && !!this._notification && this._notification !== n;
        // A question waiting for an answer (an incoming call's Accept / Decline)
        // keeps the island; everything else waits behind it ("· 1 MORE"), so its
        // buttons don't change under the pointer. Only a call goes before it.
        const call = prompt && this._classifyLiveNotification(n) === 'CALL';
        if (showing && this._promptShowing() && (!call || this._liveNotification === 'CALL')) {
            this._queueNotification(n);
            this._showMoreCount();
            return;
        }
        // A pop-up that only just appeared is read first; this one waits its turn
        // instead of wiping it away (the old behaviour lost the first of two
        // messages that came in together).
        if (showing && !this._liveNotification && n.urgency !== Urgency.CRITICAL &&
            GLib.get_monotonic_time() / 1000 - this._notifShownAt < CONFIG.NOTIF_MIN_READ_MS) {
            this._queueNotification(n);
            this._showMoreCount();
            this._shortenActivity(this._notifShownAt + CONFIG.NOTIF_MIN_READ_MS - GLib.get_monotonic_time() / 1000);
            return;
        }
        // A call, timer or question that's still open comes back after this one
        // instead of being wiped away by an ordinary message.
        if (showing && !this._notifGone && (this._liveNotification || this._notifPrompt))
            this._queueNotification(this._notification);
        this._burst = 1;
        this._presentNotification(n, showing);
    }

    // "· 2 MORE" next to the app name while others are waiting
    _showMoreCount() {
        if (this._current !== 'notif' || !this._notification)
            return;
        this._fillHeader(this._notification);
        this._render();
    }

    // Open the app the notification came from and fold the island back.
    _openNotification() {
        const n = this._notification;
        const app = this._notifSourceApp;
        const alive = n && !this._notifGone;
        this._endActivity(650);
        let opened = false;
        try {
            if (alive) {
                n.activate();
                opened = true;
            }
        } catch (e) {
            console.warn(`[custom-island] activate: ${e.message}`);
        }
        // The app already withdrew it (chat read elsewhere, transient pop-up…):
        // clicking should still take you to the app.
        if (!opened && app) {
            try {
                app.activate();
            } catch (e) {
                console.warn(`[custom-island] open app: ${e.message}`);
            }
        }
    }

    _isFullscreen() {
        return !!Main.layoutManager.primaryMonitor?.inFullscreen;
    }

    _queueNotification(n) {
        if (this._notifQueue.includes(n))
            return;
        this._notifQueue.push(n);
        while (this._notifQueue.length > CONFIG.NOTIF_QUEUE_MAX) {
            const oldest = this._notifQueue.findIndex(q => !isPrompt(q));
            if (oldest < 0)
                break;
            this._notifQueue.splice(oldest, 1);
        }
    }

    // Follow a notification for as long as it exists: its app can change it (a call
    // that was answered, a new message in the same chat) or take it away.
    _watchUpdates(n) {
        if (this._watched.has(n))
            return;
        this._watched.add(n);
        n.connectObject(
            'notify::title', () => this._queueRefresh(n),
            'notify::body', () => this._queueRefresh(n),
            'notify::gicon', () => this._queueRefresh(n, true),
            'action-added', () => this._queueRefresh(n, true),
            'action-removed', () => this._queueRefresh(n, true),
            'destroy', () => this._onWithdrawn(n), this);
    }

    _onWithdrawn(n) {
        this._watched.delete(n);
        this._changed.delete(n);
        const waited = this._notifQueue.includes(n);
        this._notifQueue = this._notifQueue.filter(q => q !== n);
        if (this._notification !== n) {
            if (waited)
                this._showMoreCount();
            return;
        }
        // Keep showing it until it times out (a quick chat notification shouldn't vanish
        // before you read it), but don't touch the dead object: a click opens the app instead.
        const prompt = this._notifPrompt;
        this._notifGone = true;
        // a live activity is over, and a withdrawn question can't be answered
        if (this._activity?.kind === 'notif' && (this._activity.sticky || prompt))
            this._endActivity();
    }

    // An update sets one property after the other: look at it once they're all in.
    _queueRefresh(n, quiet = false) {
        this._changed.set(n, (this._changed.get(n) ?? false) || !quiet);
        if (this._refreshId)
            return;
        this._refreshId = GLib.idle_add(GLib.PRIORITY_DEFAULT, () => {
            this._refreshId = 0;
            const changed = [...this._changed];
            this._changed.clear();
            for (const [m, text] of changed) {
                if (this._notification === m && this._activity?.kind === 'notif')
                    this._refreshNotification(m);
                else if (text && !this._notifQueue.includes(m))
                    this._onNotification(m); // new text in one that was already shown
            }
            return GLib.SOURCE_REMOVE;
        });
    }

    _refreshNotification(n) {
        if (isPrompt(n) !== this._notifPrompt) {
            this._presentNotification(n, true); // became a question, or was answered elsewhere
            return;
        }
        this._fillNotification(n);
        this._render();
    }

    // Waiting notifications show one after another. A long backlog (held back
    // while a fullscreen app was in front) shows just the newest with a count.
    _nextNotification() {
        if (this._activity)
            return;
        this._notifQueue = this._notifQueue.filter(n => n.source && (!n.acknowledged || isPrompt(n)));
        // questions first, each by itself, also in front of a fullscreen app
        const asking = this._notifQueue.findIndex(isPrompt);
        let next;
        if (asking >= 0) {
            this._burst = 1;
            [next] = this._notifQueue.splice(asking, 1);
        } else if (this._isFullscreen()) {
            return;
        } else if (this._later) {
            const {kind, ms, at} = this._later;
            this._later = null;
            if (GLib.get_monotonic_time() / 1000 - at < 15000)
                this._showActivity(kind, ms);
            else
                this._nextNotification();
            return;
        } else if (!this._notifQueue.length) {
            return;
        } else if (this._notifQueue.length > 3) {
            this._burst = this._notifQueue.length;
            next = this._notifQueue[this._notifQueue.length - 1];
            this._notifQueue = [];
        } else {
            this._burst = 1;
            next = this._notifQueue.shift();
        }
        this._presentNotification(next, false);
    }

    _fillNotification(n) {
        const strip = s => (s ?? '').replace(/<[^>]*>/g, '').replace(/\s*\n\s*/g, ' ').trim();
        // The sender's picture with the app's icon on its corner, like the phone.
        const appIcon = n.source?.icon ?? null;
        const picture = n.gicon ?? null;
        const both = picture && appIcon && !picture.equal(appIcon);
        this._notifIcon.gicon = picture ?? appIcon ?? themed('preferences-system-notifications-symbolic');
        this._notifBadge.gicon = both ? appIcon : null;
        this._notifBadge.visible = !!both;
        this._liveNotification = this._classifyLiveNotification(n);
        this._fillHeader(n);
        // Phone notifications (Notify Bridge) put "WhatsApp · Mom" in the title;
        // the app is already in the header, so show just "Mom".
        const source = (n.source?.title ?? '').replace(/\s*\(phone\)$/i, '');
        let title = strip(n.title);
        if (source && title.startsWith(`${source} · `))
            title = title.slice(source.length + 3);
        this._notifTitle.text = title;
        // keep the message's own line breaks; only the markup and extra blank lines go
        this._notifBody.text = (n.body ?? '').replace(/<[^>]*>/g, '').replace(/[ \t]*\n[ \t]*/g, '\n').replace(/\n{3,}/g, '\n\n').trim();
        this._notifBody.visible = !!this._notifBody.text;
        this._notifUrl = this._findUrl(n.body, n.title);
        this._notifLinkLabel.text = this._notifUrl ? this._prettyUrl(this._notifUrl) : '';
        this._notifLink.visible = !!this._notifUrl;
        this._views.notif.accessible_name =
            [n.source?.title, title, this._notifBody.text].filter(Boolean).join(', ');
        this._fillActions(n);
        this._fitNotification();
    }

    _fillHeader(n) {
        const app = (n.source?.title ?? '').toUpperCase();
        const activity = this._liveNotification ? 'LIVE · ' + this._liveNotification : app;
        const waiting = this._notifQueue.length;
        const more = waiting > 0 ? `${waiting} MORE`
            : this._burst > 1 ? `${this._burst} NEW` : '';
        this._notifApp.text = [activity, more].filter(Boolean).join('  ·  ');
        this._notifApp.visible = !!this._notifApp.text;
    }

    // The open card's buttons: the app's own (Reply, Mark as read…), Clear, Open.
    _fillActions(n) {
        this._notifActions.destroy_all_children();
        if (!this._notifExpanded) {
            this._notifActions.visible = false;
            return;
        }
        if (this._notifPrompt) {
            // just its own answers; the last one ("Accept") is the main button
            const own = (n.actions ?? []).slice(0, 3);
            this._placeActions(own.map((action, i) => {
                const b = new St.Button({
                    style_class: i === own.length - 1 ? 'ci-notif-action ci-notif-action-primary' : 'ci-notif-action',
                    can_focus: true, label: action.label,
                });
                b.connect('clicked', () => {
                    // First let go of it: answering destroys it, which brings up the next
                    // one, and closing after that closed the wrong question.
                    this._endActivity(400);
                    try {
                        action.activate();
                    } catch (e) {
                        console.warn(`[custom-island] ${action.label}: ${e.message}`);
                    }
                });
                return b;
            }));
            return;
        }
        const buttons = [];
        const button = (label, primary, run) => {
            const b = new St.Button({
                style_class: primary ? 'ci-notif-action ci-notif-action-primary' : 'ci-notif-action',
                can_focus: true, label,
            });
            b.connect('clicked', () => {
                try {
                    run();
                } catch (e) {
                    console.warn(`[custom-island] ${label}: ${e.message}`);
                }
            });
            buttons.push(b);
        };
        const alive = !this._notifGone;
        // An app's own "Dismiss" or "Open on phone" does what our Clear or Open would.
        const own = alive ? (n.actions ?? []).slice(0, 2) : [];
        const opens = a => /^open( on phone)?$/i.test(a.label.trim());
        const clears = a => /^(dismiss|clear)$/i.test(a.label.trim());
        if (alive) {
            for (const action of own) {
                button(action.label, opens(action), () => {
                    this._endActivity(650);
                    action.activate();
                });
            }
        }
        if (!own.some(clears)) {
            button('Clear', false, () => {
                if (alive && !this._liveNotification)
                    n.destroy();
                this._endActivity();
            });
        }
        if (!own.some(opens))
            button('Open', true, () => this._openNotification());
        this._placeActions(buttons);
    }

    _expandNotification() {
        const n = this._notification;
        if (!n)
            return;
        this._notifExpanded = true;
        this._fillActions(n);
        this._fitNotification();
        this._kick();
        this._render();
        this._shortenActivity(9000); // stays while you read it
    }

    _classifyLiveNotification(n) {
        const plain = s => (s ?? '').replace(/<[^>]*>/g, ' ').toLowerCase();
        // NotifyBridge names forwarded apps "WhatsApp (phone)": that marks the
        // device, not a call, so drop it before matching app names.
        const app = plain(n.source?.title).replace(/\s*\(phone\)\s*$/, '').trim();
        const text = [app, n.title, n.body].map(plain).join(' ');
        if (/\b(timer|stopwatch|countdown|alarm)\b/.test(text) || /\b(clock|timers?)\b/.test(app))
            return 'TIMER';
        if (/\b(navigation|navigating|route|turn left|turn right|arriving|destination)\b/.test(text) ||
            /\b(maps?|waze|navigation)\b/.test(app))
            return 'NAVIGATION';
        if (/\b(incoming call|ongoing call|in call|call in progress|calling|ringing)\b/.test(text) ||
            /^(phone|calls?|dialer|telecom|phone services)$/.test(app))
            return 'CALL';
        // Sticky / resident notifications often are live activities.
        if (n.resident || n.isResident)
            return 'LIVE';
        return null;
    }

    _presentNotification(n, replacing) {
        const v = this._views.notif;
        // A question that needs an answer (urgent, with buttons, e.g. "Accept
        // files?") opens straight away with its buttons and waits for you.
        this._notifPrompt = isPrompt(n);
        this._notifExpanded = this._notifPrompt; // others start folded
        this._notifGone = false;
        // Now, not in the deferred redraw below: _showActivity needs it to make a
        // call "sticky" (it ends when the call does, not after the 60 s prompt timeout).
        this._liveNotification = this._classifyLiveNotification(n);
        // Before the fade below: with animations switched off it ends at once, and
        // used to leave the old text and buttons in place.
        this._notification = n;
        this._watchUpdates(n);
        if (replacing && this._current === 'notif') {
            // old text fades out, new text fades in, and the island gives a little bounce
            v.remove_all_transitions();
            v.ease({
                opacity: 0, scale_x: 0.96, scale_y: 0.96,
                duration: 90, mode: Clutter.AnimationMode.EASE_IN_QUAD,
                onStopped: () => {
                    if (this._notification !== n || !this._soup)
                        return; // an even newer one took over
                    this._fillNotification(n);
                    this._render(); // the new text may need a different height
                    v.ease({
                        opacity: 255, scale_x: 1, scale_y: 1,
                        duration: 240, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
                    });
                },
            });
            this._kick();
        } else {
            this._fillNotification(n);
        }
        this._notifSourceApp = n.source?.app ?? null;
        this._notifShownAt = GLib.get_monotonic_time() / 1000;
        // Calls, navigation and timers are live activities: they stay up until their
        // notification is withdrawn; ordinary notifications use a readable timeout.
        const chars = (n.title?.length ?? 0) + (n.body?.length ?? 0);
        let ms = Math.min(CONFIG.NOTIF_MS + Math.max(0, chars - 60) * 45, 14000);
        if (this._notifQueue.length)
            ms = Math.min(ms, 3000); // others are waiting
        if (this._notifPrompt)
            ms = 0; // waits for an answer; its sender takes it away when that's too late
        this._showActivity('notif', ms, !!this._liveNotification);
    }

    // a quick swell-and-settle, like the island reacting to something new
    _kick() {
        if (!this._animated())
            return;
        this.set_pivot_point(0.5, 0.5);
        this.remove_transition('scale-x');
        this.remove_transition('scale-y');
        this.ease({
            scale_x: 1.045, scale_y: 1.045,
            duration: 110, mode: Clutter.AnimationMode.EASE_OUT_QUAD,
            onComplete: () => this.ease({
                scale_x: 1, scale_y: 1,
                duration: 460, mode: Clutter.AnimationMode.EASE_OUT_BACK,
            }),
        });
    }

    // ------------------------------------------------------------ links --
    // Links in a notification: <a href> markup first, then plain URLs.
    _findUrl(...texts) {
        for (const t of texts) {
            const href = /<a\s[^>]*href=["']([^"']+)["']/i.exec(t ?? '');
            if (href && /^(https?|mailto):/i.test(href[1]))
                return href[1];
        }
        for (const t of texts) {
            const m = /\b(?:https?:\/\/|www\.)[^\s<>"']+/i.exec((t ?? '').replace(/<[^>]*>/g, ' '));
            if (m)
                return this._normaliseUrl(m[0].replace(/[.,;:!?)\]}>]+$/, ''));
        }
        return null;
    }

    _normaliseUrl(u) {
        return /^www\./i.test(u) ? `https://${u}` : u;
    }

    // "https://www.example.com/some/long/path?x=1" → "example.com/some/long/path"
    _prettyUrl(u) {
        if (u.startsWith('mailto:'))
            return u.slice(7);
        return u.replace(/^https?:\/\//i, '').replace(/^www\./i, '').replace(/[?#].*$/, '').replace(/\/$/, '');
    }

    _openUri(uri) {
        try {
            Gio.AppInfo.launch_default_for_uri(uri, global.create_app_launch_context(0, -1));
        } catch (e) {
            console.warn(`[custom-island] open ${uri}: ${e.message}`);
        }
    }

    // Like OriginOS: copy a link or an email address and the island offers to open it.
    _setupClipboard() {
        const selection = global.display.get_selection();
        selection.connectObject('owner-changed', (_sel, type) => {
            if (type !== Meta.SelectionType.SELECTION_CLIPBOARD)
                return;
            // Password managers (KeePassXC, KDE apps…) tag what they copy as secret.
            const secret = (selection.get_mimetypes(type) ?? [])
                .includes('x-kde-passwordManagerHint');
            St.Clipboard.get_default().get_text(St.ClipboardType.CLIPBOARD, (_c, text) => {
                if (!this._soup)
                    return; // the island is gone
                // Clipboard sync: what you copy here goes to the phone (Notify Bridge),
                // but never a password.
                if (text && text !== this._fromPhone && !secret && !this._looksSecret(text.trim()))
                    this._sendClipboardToPhone(text);
                if (CONFIG.COPIED_LINKS)
                    this._onCopied(text, secret);
            });
        }, this);

        // Notify Bridge puts the phone's copies on this computer's clipboard through
        // here (GNOME doesn't let a background app set the clipboard on Wayland).
        const xml = `<node><interface name="in.staad.CustomIsland">
            <method name="SetClipboard"><arg type="s" direction="in" name="text"/></method>
            <method name="Transfer"><arg type="s" direction="in" name="state"/></method>
        </interface></node>`;
        this._dbus = Gio.DBusExportedObject.wrapJSObject(xml, {
            SetClipboard: text => {
                this._fromPhone = text;
                St.Clipboard.get_default().set_text(St.ClipboardType.CLIPBOARD, text);
            },
            Transfer: json => {
                try {
                    this.showTransfer(JSON.parse(json));
                } catch (e) {
                    console.warn(`[custom-island] transfer: ${e.message}`);
                }
            },
        });
        try {
            this._dbus.export(Gio.DBus.session, '/in/staad/CustomIsland');
        } catch (e) {
            console.warn(`[custom-island] D-Bus export: ${e.message}`);
            this._dbus = null;
        }
    }

    // Hand copied text to the Phone Notify receiver, if it's running.
    _sendClipboardToPhone(text) {
        const path = GLib.build_filenamev([GLib.get_user_runtime_dir(), 'phone-notify.sock']);
        if (!GLib.file_test(path, GLib.FileTest.EXISTS) || text.length > 100000)
            return;
        const line = JSON.stringify({cmd: 'clipboard', text}) + '\n';
        const client = new Gio.SocketClient();
        client.connect_async(Gio.UnixSocketAddress.new(path), null, (c, res) => {
            let conn;
            try {
                conn = c.connect_finish(res);
            } catch (e) {
                return; // receiver not running
            }
            conn.get_output_stream().write_bytes_async(
                new GLib.Bytes(new TextEncoder().encode(line)), GLib.PRIORITY_DEFAULT, null, (o, r) => {
                    try {
                        o.write_bytes_finish(r);
                    } catch (e) {
                        console.warn(`[custom-island] clipboard to phone: ${e.message}`);
                    }
                    conn.close_async(GLib.PRIORITY_DEFAULT, null, null);
                });
        });
    }

    // Copy & Go: recognise links, emails, phone numbers and plain text.
    // `secret`: the app that copied it marked it as a password.
    _onCopied(text, secret = false) {
        const t = (text ?? '').trim();
        if (!t || t.length > 20000 || this._isFullscreen())
            return;
        // Nothing to suggest for a password: don't put it on screen, or offer to
        // send it to a search engine.
        if (secret)
            return;
        // GNOME reports each copy once (some apps twice in a row): only a repeat
        // within a second is the same copy. Copying the same text again later is
        // a new copy and shows the island again.
        const now = GLib.get_monotonic_time();
        if (t === this._copiedText && now - (this._copiedAt ?? 0) < 1e6)
            return;
        this._copiedText = t;
        this._copiedAt = now;

        const single = !/\s/.test(t);
        let icon, kind, shown, actions;
        if (single && /^(https?:\/\/|www\.)[^\s]+\.[^\s]+/i.test(t)) {
            const url = this._normaliseUrl(t);
            [icon, kind, shown] = ['web-browser-symbolic', 'COPY & GO', this._prettyUrl(url)];
            actions = [['Open', true, () => this._openUri(url)]];
        } else if (single && /^[^\s@]+@[^\s@]+\.[a-z]{2,}$/i.test(t)) {
            [icon, kind, shown] = ['mail-unread-symbolic', 'COPY & GO', t];
            actions = [['Write', true, () => this._openUri(`mailto:${t}`)]];
        } else if (this._isPhone(t)) {
            const number = t.replace(/[^\d+]/g, '');
            [icon, kind, shown] = ['call-start-symbolic', 'COPY & GO', t];
            actions = [
                ['Call', true, () => this._openUri(`tel:${number}`)],
                ['Message', false, () => this._openUri(`sms:${number}`)],
                ['New contact', false, () => this._openContacts(number)],
            ];
        } else if (this._looksSecret(t)) {
            // looks like a password: never put it on screen, and no Search button
            // (a click on the card would have sent it to Google)
            [icon, kind, shown] = ['dialog-password-symbolic', 'COPIED', '••••••••'];
            actions = [];
        } else {
            const q = encodeURIComponent(t.slice(0, 1000));
            [icon, kind] = ['edit-copy-symbolic', 'COPY & GO'];
            shown = t.replace(/\s+/g, ' ').slice(0, 200);
            actions = [
                ['Search', true, () => this._openUri(`https://www.google.com/search?q=${q}`)],
                ['Translate', false, () => this._openUri(`https://translate.google.com/?sl=auto&op=translate&text=${q}`)],
            ];
        }
        this._linkIcon.icon_name = icon;
        this._linkKind.text = t === (this._fromPhone ?? '').trim() ? 'FROM PHONE' : kind;
        this._linkText.text = shown;
        this._linkActions.destroy_all_children();
        for (const [label, primary, run] of actions) {
            const b = new St.Button({
                style_class: primary ? 'ci-open' : 'ci-open ci-open-secondary',
                label, can_focus: true, y_align: Clutter.ActorAlign.CENTER,
            });
            b.connect('clicked', () => {
                run();
                this._endActivity();
            });
            this._linkActions.add_child(b);
        }
        this._linkPrimary = actions[0]?.[2] ?? null;
        this._linkActions.visible = actions.length > 0;
        this._fitLink();
        this._showActivity('link', CONFIG.LINK_MS);
    }

    _isPhone(t) {
        if (!/^[+()0-9][0-9 ()\-.]{5,20}$/.test(t))
            return false;
        const digits = (t.match(/\d/g) || []).length;
        return digits >= 7 && digits <= 15;
    }

    _openContacts(number) {
        St.Clipboard.get_default().set_text(St.ClipboardType.CLIPBOARD, number);
        const ids = ['org.gnome.Contacts.desktop', 'org.gnome.Evolution.desktop', 'gnome-contacts.desktop'];
        for (const id of ids) {
            try {
                const app = Gio.DesktopAppInfo.new(id);
                if (app) {
                    app.launch([], global.create_app_launch_context(0, -1));
                    return;
                }
            } catch {
                // try the next contacts app
            }
        }
        this._openUri(`tel:${number}`);
    }

    // one word, 8–64 characters, mixing letters and digits, and not a web address
    _looksSecret(t) {
        return !/\s/.test(t) && t.length >= 8 && t.length <= 64 &&
            /[a-z]/i.test(t) && /[0-9]/.test(t) && !/^[a-z0-9.-]+\.[a-z]{2,}$/i.test(t);
    }

    _openCopied() {
        this._linkPrimary?.();
        this._endActivity();
    }

    // ----------------------------------------------- privacy / hotspot --
    _setupPrivacy() {
        this._privacy = new PrivacyMonitor(() => this._render(), () => CONFIG.PRIVACY_INDICATORS);
        this._privacy.start();
    }

    // ---------------------------------------------------------- battery --
    _setupBattery() {
        Gio.DBusProxy.new(
            Gio.DBus.system, Gio.DBusProxyFlags.NONE, null,
            'org.freedesktop.UPower', '/org/freedesktop/UPower/devices/DisplayDevice',
            'org.freedesktop.UPower.Device', this._cancellable,
            (_o, res) => {
                let proxy;
                try {
                    proxy = Gio.DBusProxy.new_finish(res);
                } catch {
                    return;
                }
                const get = k => proxy.get_cached_property(k)?.unpack();
                if (!get('IsPresent'))
                    return;
                this._upower = proxy;
                let lastState = get('State');
                proxy.connectObject('g-properties-changed', () => {
                    const state = get('State'); // 1 charging, 2 discharging, 4 full
                    const pct = Math.round(get('Percentage') ?? 0);
                    const wasOnBattery = lastState === 2 || lastState === 6;
                    lastState = state;
                    if (!wasOnBattery || (state !== 1 && state !== 4) || !CONFIG.SHOW_CHARGING)
                        return;
                    this._chargeText.text = state === 4 ? 'Fully charged' : 'Charging';
                    this._chargePercent.text = `${pct}%`;
                    this._showActivity('charge', CONFIG.CHARGE_MS);
                }, this);
            });
    }

    // ---------------------------------------------------------- cleanup --
    _onDestroy() {
        this._cancellable.cancel();
        for (const id of this._ids)
            GLib.source_remove(id);
        this._ids.clear();
        if (this._tickId)
            GLib.source_remove(this._tickId);
        if (this._posId)
            GLib.source_remove(this._posId);
        if (this._relayoutId)
            GLib.source_remove(this._relayoutId);
        if (this._refreshId)
            GLib.source_remove(this._refreshId);
        this._releaseKeys();
        const tray = Main.messageTray;
        this._setKey(() => tray._expandActiveNotification?.());
        if (this._overFullscreen)
            enableUnredirect();
        this._overFullscreen = false;
        this._activity = null;
        this._timeline?.stop();
        this._timeline = null;
        if (this._btSub)
            Gio.DBus.system.signal_unsubscribe(this._btSub);
        this._dbus?.unexport();
        this._dbus = null;
        this._privacy?.destroy();
        this._privacy = null;
        this._mpris?.destroy();
        this._soup.abort();
        this._soup = null;

        for (const name of this._osdPatched)
            delete this._osdMgr[name]; // falls back to the prototype method

        if (this._bannersSuppressed) {
            // drop banners queued while blocked so they don't all pop up now
            // (but when the extension is switched off, GNOME asks what's still unanswered)
            delete tray.bannerBlocked; // back to GNOME's own getter/setter
            if (Array.isArray(tray._notificationQueue))
                tray._notificationQueue = tray._notificationQueue.filter(
                    n => this.leaving && isPrompt(n) && !closedPrompts.has(n));
            tray.bannerBlocked = false;
        }

        if (this._dateMenu)
            this._dateMenu.container.opacity = 255;
        this._clock = null;
    }
});
