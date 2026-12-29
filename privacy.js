// Mic / camera / Wi-Fi hotspot watchers for sticky island pills.
//
// Mic:     GNOME's own sound mixer: an app recording from any input, the same
//          check as the top bar's microphone icon. Event driven, no polling.
// Camera:  `wpctl status` Video → Streams (WirePlumber), polled.
// Hotspot: NetworkManager Wi-Fi device in AP mode + `iw … station dump`.
//
// Signals are debounced (on only after a short, steady while) so a flaky probe
// or an app that opens the mic for a moment cannot flash or pin the island.

import GLib from 'gi://GLib';
import Gio from 'gi://Gio';
import GObject from 'gi://GObject';
import NM from 'gi://NM';

import * as Volume from 'resource:///org/gnome/shell/ui/status/volume.js';

const POLL_MS = 2000;
const MIC_SETTLE_MS = 1000;
// They show the input level, so they look like they're recording (GNOME skips them too).
const MIC_SKIPPED_APPS = ['org.gnome.VolumeControl', 'org.PulseAudio.pavucontrol'];
const NM_AP_MODE = 3; // NM.80211Mode.AP

export class PrivacyMonitor {
    // wantCamera: () → whether the camera has to be looked at
    constructor(onChange, wantCamera = () => true) {
        this._onChange = onChange;
        this._wantCamera = wantCamera;
        this.micActive = false;
        this.cameraActive = false;
        this.hotspotOn = false;
        this.hotspotClients = 0;

        this._destroyed = false;
        this._cancellable = new Gio.Cancellable();
        this._nm = null;
        this._nmIds = [];      // [object, handler id], disconnected in destroy()
        this._mixer = null;
        this._mixerIds = [];
        this._micTimer = 0;
        this._pollId = 0;
        this._busy = false;
        this._camHits = 0;
    }

    start() {
        this._setupMic();
        this._setupHotspot();
        this._pollId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, POLL_MS, () => {
            this._poll();
            return GLib.SOURCE_CONTINUE;
        });
        this._poll();
    }

    destroy() {
        this._destroyed = true;
        this._cancellable.cancel();
        if (this._pollId) {
            GLib.source_remove(this._pollId);
            this._pollId = 0;
        }
        if (this._micTimer) {
            GLib.source_remove(this._micTimer);
            this._micTimer = 0;
        }
        for (const id of this._mixerIds)
            GObject.signal_handler_disconnect(this._mixer, id);
        this._mixerIds = [];
        this._mixer = null;
        // Not obj.disconnect(id): NM.Device.disconnect() takes the device offline.
        for (const [obj, id] of this._nmIds)
            GObject.signal_handler_disconnect(obj, id);
        this._nmIds = [];
        this._nm = null;
    }

    _set(prop, value) {
        if (this._destroyed || this[prop] === value)
            return;
        this[prop] = value;
        this._onChange();
    }

    // -------------------------------------------------------------- mic --
    _setupMic() {
        try {
            this._mixer = Volume.getMixerControl();
        } catch (e) {
            console.warn(`[custom-island] mic monitor: ${e.message}`);
            return;
        }
        const check = () => this._checkMic();
        for (const signal of ['stream-added', 'stream-removed', 'state-changed'])
            this._mixerIds.push(this._mixer.connect(signal, check));
        check();
    }

    _recording() {
        return this._mixer.get_source_outputs().some(
            out => !MIC_SKIPPED_APPS.includes(out.get_application_id()));
    }

    _checkMic() {
        if (!this._recording()) {
            if (this._micTimer) {
                GLib.source_remove(this._micTimer);
                this._micTimer = 0;
            }
            this._set('micActive', false);
            return;
        }
        if (this.micActive || this._micTimer)
            return;
        // turn on only if it's still recording a moment later
        this._micTimer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, MIC_SETTLE_MS, () => {
            this._micTimer = 0;
            this._set('micActive', this._recording());
            return GLib.SOURCE_REMOVE;
        });
    }

    // ----------------------------------------------------------- camera --
    _poll() {
        this._refreshHotspotClients();
        if (this._busy)
            return;
        if (!this._wantCamera()) {
            this._setCamera(false); // switched off in the settings: no need to look
            return;
        }
        this._busy = true;
        this._run(['wpctl', 'status'], out => {
            this._busy = false;
            this._setCamera(this._videoStreamActive(out));
        }, () => {
            this._busy = false;
            this._setCamera(false);
        });
    }

    // Two positives in a row to turn on; the first negative turns it off.
    _setCamera(raw) {
        this._camHits = raw ? Math.min(2, this._camHits + 1) : 0;
        this._set('cameraActive', this._camHits >= 2);
    }

    _run(argv, ok, fail) {
        let proc;
        try {
            proc = Gio.Subprocess.new(argv,
                Gio.SubprocessFlags.STDOUT_PIPE | Gio.SubprocessFlags.STDERR_SILENCE);
        } catch {
            fail();
            return;
        }
        proc.communicate_utf8_async(null, this._cancellable, (_p, res) => {
            if (this._destroyed)
                return;
            let stdout;
            try {
                [, stdout] = proc.communicate_utf8_finish(res);
            } catch {
                fail();
                return;
            }
            ok(stdout ?? '');
        });
    }

    // True only when WirePlumber lists a client under Video → Streams:
    //   Video
    //    ├─ Devices: …
    //    ├─ Streams:
    //    │      72. Firefox
    _videoStreamActive(text) {
        let inVideo = false;
        let inStreams = false;
        for (const raw of text.split('\n')) {
            if (/^\s*Video\s*$/.test(raw)) {
                inVideo = true;
                inStreams = false;
                continue;
            }
            if (!inVideo)
                continue;
            if (/^\s*(Audio|Settings)\s*$/.test(raw))
                break;
            if (/Streams:\s*$/.test(raw)) {
                inStreams = true;
                continue;
            }
            if (!inStreams)
                continue;
            // left the streams for another Video subsection
            if (/Devices:|Sources:|Sinks:|Filters:|endpoints:/i.test(raw)) {
                inStreams = false;
                continue;
            }
            if (/\d+\.\s+\S+/.test(raw))
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------- hotspot --
    _setupHotspot() {
        // async: the synchronous NM.Client.new() would hold up the shell at login
        NM.Client.new_async(this._cancellable, (_o, res) => {
            try {
                this._nm = NM.Client.new_finish(res);
            } catch (e) {
                if (!e.matches?.(Gio.IOErrorEnum, Gio.IOErrorEnum.CANCELLED))
                    console.warn(`[custom-island] hotspot monitor: ${e.message}`);
                return;
            }
            if (this._destroyed) {
                this._nm = null;
                return;
            }
            const refresh = () => this._refreshHotspot();
            for (const signal of ['active-connection-added', 'active-connection-removed'])
                this._nmIds.push([this._nm, this._nm.connect(signal, refresh)]);
            this._nmIds.push([this._nm, this._nm.connect('device-added', (_c, d) => this._watchDevice(d))]);
            this._nmIds.push([this._nm, this._nm.connect('device-removed', refresh)]);
            this._nm.get_devices().forEach(d => this._watchDevice(d));
            refresh();
        });
    }

    _watchDevice(d) {
        if (d.get_device_type() === NM.DeviceType.WIFI) {
            const refresh = () => this._refreshHotspot();
            this._nmIds.push([d, d.connect('notify::mode', refresh)]);
            this._nmIds.push([d, d.connect('state-changed', refresh)]);
        }
        this._refreshHotspot();
    }

    _wifiDevices() {
        if (!this._nm)
            return [];
        return this._nm.get_devices().filter(d => d.get_device_type() === NM.DeviceType.WIFI);
    }

    _isAp(d) {
        try {
            return d.get_mode() === NM_AP_MODE;
        } catch {
            return false;
        }
    }

    _refreshHotspot() {
        if (this._destroyed)
            return;
        const on = this._wifiDevices().some(d => this._isAp(d));
        if (!on)
            this.hotspotClients = 0;
        if (on === this.hotspotOn)
            return;
        this._set('hotspotOn', on);
        if (on)
            this._refreshHotspotClients();
    }

    _refreshHotspotClients() {
        if (!this.hotspotOn)
            return;
        const iface = this._wifiDevices().find(d => this._isAp(d))?.get_iface();
        if (!iface)
            return;
        this._run(['iw', 'dev', iface, 'station', 'dump'], out => {
            this._set('hotspotClients', (out.match(/^Station /gm) || []).length);
        }, () => {});
    }
}
