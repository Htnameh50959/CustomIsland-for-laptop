import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

import {Island, CONFIG} from './island.js';
import {SCHEMA, KEYS, readKey, migrateSettings} from './keys.js';

// GNOME switches extensions off on the lock screen and back on after unlocking,
// so how you unlocked is remembered here, outside the island. The fingerprint
// service announces a match (VerifyStatus "verify-match"); if one came just
// before the unlock it was the fingerprint, otherwise the password.
const unlock = {lockedAt: 0, fingerprintAt: 0, sub: 0};

function watchFingerprint() {
    if (unlock.sub)
        return;
    unlock.sub = Gio.DBus.system.signal_subscribe(null, 'net.reactivated.Fprint.Device', 'VerifyStatus',
        null, null, Gio.DBusSignalFlags.NONE, (_c, _s, _p, _i, _sig, params) => {
            const [result] = params.deep_unpack();
            if (result === 'verify-match')
                unlock.fingerprintAt = Date.now();
        });
}

export default class CustomIslandExtension extends Extension {
    enable() {
        if (unlock.sub) {
            Gio.DBus.system.signal_unsubscribe(unlock.sub); // only needed while locked
            unlock.sub = 0;
        }
        this._settings = this.getSettings(SCHEMA);
        migrateSettings(this._settings);
        for (const key of Object.keys(KEYS))
            CONFIG[KEYS[key].config] = readKey(this._settings, key);

        // Most settings are read live; layout ones need the island rebuilt.
        this._settings.connectObject('changed', (_s, key) => {
            const k = KEYS[key];
            if (!k)
                return;
            CONFIG[k.config] = readKey(this._settings, key);
            if (k.rebuild && this._island)
                this._scheduleRebuild();
            else
                this._island?.relayout();
        }, this);

        if (Main.layoutManager._startingUp) {
            this._startupId = Main.layoutManager.connect('startup-complete', () => {
                Main.layoutManager.disconnect(this._startupId);
                this._startupId = 0;
                this._create();
            });
        } else {
            this._create();
        }
    }

    _create() {
        this._island = new Island(GLib.build_filenamev([GLib.get_user_cache_dir(), 'custom-island']));
        Main.layoutManager.addChrome(this._island, {affectsInputRegion: true, trackFullscreen: true});
        // sit just above the top bar, but below popup menus
        Main.layoutManager.uiGroup.set_child_above_sibling(this._island, Main.layoutManager.panelBox);
        this._island.connect('rebuild', () => this._scheduleRebuild());
        this._island.start();
        // back from the lock screen: show what unlocked it
        if (unlock.lockedAt && !Main.sessionMode.isLocked) {
            const fp = unlock.fingerprintAt > unlock.lockedAt && Date.now() - unlock.fingerprintAt < 20000;
            unlock.lockedAt = 0;
            this._unlockedId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 350, () => {
                this._unlockedId = 0;
                this._island?.showUnlocked(fp ? 'fingerprint' : 'password');
                return GLib.SOURCE_REMOVE;
            });
        }
    }

    _destroyIsland() {
        if (this._island) {
            Main.layoutManager.removeChrome(this._island);
            this._island.destroy();
            this._island = null;
        }
    }

    // wait for slider drags to settle before rebuilding
    _scheduleRebuild() {
        if (this._rebuildId)
            GLib.source_remove(this._rebuildId);
        this._rebuildId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 120, () => {
            this._rebuildId = 0;
            this._destroyIsland();
            this._create();
            return GLib.SOURCE_REMOVE;
        });
    }

    disable() {
        if (Main.sessionMode.isLocked) {
            unlock.lockedAt = Date.now();
            watchFingerprint(); // stays on while locked, to hear the fingerprint match
        }
        if (this._startupId) {
            Main.layoutManager.disconnect(this._startupId);
            this._startupId = 0;
        }
        if (this._rebuildId) {
            GLib.source_remove(this._rebuildId);
            this._rebuildId = 0;
        }
        if (this._unlockedId) {
            GLib.source_remove(this._unlockedId);
            this._unlockedId = 0;
        }
        this._settings?.disconnectObject(this);
        this._settings = null;
        if (this._island && !Main.sessionMode.isLocked)
            this._island.leaving = true;
        this._destroyIsland();
    }
}
