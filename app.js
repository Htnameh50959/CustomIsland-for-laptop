// Custom Island in the app menu: is it running, on/off, every setting, and uninstall.
// Started by app/custom-island.sh. Works without GNOME Shell running.
import Adw from 'gi://Adw?version=1';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Gtk from 'gi://Gtk?version=4.0';
import {programInvocationName} from 'system';

import {SCHEMA} from './keys.js';
import {addSettingsPages} from './settingsui.js';
import {updateRow} from './updaterow.js';

const APP_ID = 'io.github.Htnameh50959.CustomIsland';
const HERE = Gio.File.new_for_uri(import.meta.url).get_parent();
const file = name => HERE.resolve_relative_path(name).get_path();
const metadata = JSON.parse(new TextDecoder().decode(GLib.file_get_contents(file('metadata.json'))[1]));
const UUID = metadata.uuid;
let installed = null;       // the package's version; null when it's not from the package
try {
    installed = new TextDecoder().decode(GLib.file_get_contents(file('VERSION'))[1]).trim();
} catch {
    // installed with install.sh
}
const desktops = (GLib.getenv('XDG_CURRENT_DESKTOP') ?? '').split(':');
const inGnome = desktops.includes('GNOME');

// Gleam OS and other Cutefish desktops have an island of their own: standalone/island.py.
const ISLAND = `${APP_ID}.Island`;
const ISLAND_PATH = '/io/github/Htnameh50959/CustomIsland/Island';
const onCutefish = !inGnome && (desktops.includes('Cutefish') || hasOwner('org.cutefish.Services'));

function hasOwner(name) {
    try {
        return Gio.DBus.session.call_sync('org.freedesktop.DBus', '/org/freedesktop/DBus', 'org.freedesktop.DBus',
            'NameHasOwner', new GLib.Variant('(s)', [name]), null, Gio.DBusCallFlags.NONE, 1000, null).deepUnpack()[0];
    } catch {
        return false;
    }
}

const startIsland = (...args) =>
    Gio.Subprocess.new(['/usr/bin/python3', '-I', file('standalone/island.py'), ...args], Gio.SubprocessFlags.NONE);

// The version of the island that runs, or null when none does.
function runningIsland() {
    try {
        return Gio.DBus.session.call_sync(ISLAND, ISLAND_PATH, 'org.freedesktop.DBus.Properties', 'Get',
            new GLib.Variant('(ss)', [ISLAND, 'Version']), null, Gio.DBusCallFlags.NO_AUTO_START, 1000, null)
            .recursiveUnpack()[0];
    } catch {
        return null;
    }
}

function islandSettings() {
    const source = Gio.SettingsSchemaSource.new_from_directory(
        file('schemas'), Gio.SettingsSchemaSource.get_default(), false);
    return new Gio.Settings({settings_schema: source.lookup(SCHEMA, true)});
}

// GNOME's list of extensions that are on; null when GNOME isn't installed.
function shellSettings() {
    const schema = Gio.SettingsSchemaSource.get_default()?.lookup('org.gnome.shell', true);
    return schema ? new Gio.Settings({settings_schema: schema}) : null;
}

const isOn = shell => !shell.get_boolean('disable-user-extensions') &&
    shell.get_strv('enabled-extensions').includes(UUID) &&
    !shell.get_strv('disabled-extensions').includes(UUID);

function setOn(shell, on) {
    const without = key => shell.get_strv(key).filter(u => u !== UUID);
    if (on) {
        shell.set_boolean('disable-user-extensions', false);
        shell.set_strv('disabled-extensions', without('disabled-extensions'));
        shell.set_strv('enabled-extensions', [...without('enabled-extensions'), UUID]);
    } else {
        shell.set_strv('enabled-extensions', without('enabled-extensions'));
    }
}

// What the running GNOME Shell knows about the island: {} if it hasn't loaded it, null if there is no shell.
function askShell(done) {
    Gio.DBus.session.call('org.gnome.Shell', '/org/gnome/Shell', 'org.gnome.Shell.Extensions',
        'GetExtensionInfo', new GLib.Variant('(s)', [UUID]), null,
        Gio.DBusCallFlags.NO_AUTO_START, 3000, null, (bus, result) => {
            let info = null;
            try {
                [info] = bus.call_finish(result).recursiveUnpack();
            } catch {
                // no GNOME Shell in this session
            }
            done(info);
        });
}

function describe(info, shell) {
    if (!shell) {
        return ['GNOME isn’t installed',
            'The island is part of GNOME’s top bar, so it can’t appear on this desktop. Install GNOME, run install.sh again, then choose GNOME when you log in.'];
    }
    if (!inGnome || !info) {
        return ['Not in a GNOME session',
            'The island is part of GNOME’s top bar. Log out and choose GNOME when you log in. Settings you change here are kept for then.'];
    }
    if (!Object.keys(info).length)
        return ['Log out and back in', 'GNOME finds newly installed extensions only when you log in.'];
    if (info.state === 3)
        return ['Something went wrong', info.error || 'GNOME couldn’t start the island.'];
    if (info.state === 4)
        return ['Doesn’t fit this GNOME version', `Made for GNOME ${metadata['shell-version'].join(', ')}.`];
    if (info.state === 1 && installed && info['version-name'] !== installed)
        return ['Log out and back in', `Version ${installed} is installed. GNOME still runs the one from before.`];
    if (info.state === 1)
        return ['The island is on', 'It appears when there is something to show, such as music or a notification.'];
    return ['The island is off', 'Turn it on below.'];
}

function uninstall(window) {
    const keep = new Gtk.CheckButton({label: 'Keep my settings', halign: Gtk.Align.CENTER});
    const ask = new Adw.AlertDialog({
        heading: 'Uninstall Custom Island?',
        body: 'The island, this app and its settings are removed from this computer.',
        extra_child: keep,
    });
    ask.add_response('cancel', 'Cancel');
    ask.add_response('uninstall', 'Uninstall');
    ask.set_response_appearance('uninstall', Adw.ResponseAppearance.DESTRUCTIVE);
    ask.connect('response', (_d, response) => {
        if (response !== 'uninstall')
            return;
        window.sensitive = false;
        const finish = (heading, body, quit) => {
            window.sensitive = true;
            const end = new Adw.AlertDialog({heading, body});
            end.add_response('ok', quit ? 'Close' : 'OK');
            end.connect('response', () => quit && window.close());
            end.present(window);
        };
        try {
            const args = ['bash', file('uninstall.sh'), ...keep.active ? ['--keep-settings'] : []];
            const run = Gio.Subprocess.new(args,
                Gio.SubprocessFlags.STDOUT_PIPE | Gio.SubprocessFlags.STDERR_MERGE);
            run.communicate_utf8_async(null, null, (_p, result) => {
                const [, output] = run.communicate_utf8_finish(result);
                if (run.get_successful())
                    finish('Custom Island is removed', 'To have it back, run install.sh again.', true);
                else
                    finish('Couldn’t uninstall', output.trim(), false);
            });
        } catch (e) {
            finish('Couldn’t uninstall', e.message, false);
        }
    });
    ask.present(window);
}

// The two rows at the top on Cutefish: whether the island runs, and on/off.
function standaloneRows(window, settings) {
    const status = new Adw.ActionRow({title_lines: 0, subtitle_lines: 0, use_markup: false});
    const toggle = new Adw.SwitchRow({title: 'Show the island'});
    const describeIt = running => {
        [status.title, status.subtitle] = running
            ? ['The island is on', 'It appears at the top of the screen when there is something to show, such as music or a notification.']
            : settings.get_boolean('show-island')
                ? ['The island isn’t running', 'Turn it off and on again below. If that doesn’t help, log out and back in.']
                : ['The island is off', 'Turn it on below.'];
    };
    settings.bind('show-island', toggle, 'active', Gio.SettingsBindFlags.DEFAULT);
    // It stops by itself when it's turned off
    const changed = settings.connect('changed::show-island', () => {
        Gio.Settings.sync();
        if (settings.get_boolean('show-island'))
            startIsland();
    });
    const watch = Gio.bus_watch_name(Gio.BusType.SESSION, ISLAND, Gio.BusNameWatcherFlags.NONE,
        () => describeIt(true), () => describeIt(false));
    window.connect('close-request', () => {
        settings.disconnect(changed);
        Gio.bus_unwatch_name(watch);
        return false;
    });
    if (settings.get_boolean('show-island')) {
        const running = runningIsland();
        if (running === null)
            startIsland();
        else if (installed && running !== installed)
            startIsland('--replace');
    }
    return [status, toggle];
}

function gnomeRows(window) {
    const shell = shellSettings();
    const status = new Adw.ActionRow({title_lines: 0, subtitle_lines: 0, use_markup: false});
    const refresh = () => askShell(info => {
        [status.title, status.subtitle] = describe(info, shell);
    });

    const toggle = new Adw.SwitchRow({title: 'Show the island', sensitive: shell !== null});
    if (shell) {
        const load = () => {
            toggle.active = isOn(shell);
            refresh();
        };
        load();
        toggle.connect('notify::active', () => {
            if (toggle.active !== isOn(shell))
                setOn(shell, toggle.active);
        });
        shell.connect('changed', load);
        window._shell = shell; // keep alive with the window
    }

    // GNOME says when it has really turned the island on or off
    const sub = Gio.DBus.session.signal_subscribe('org.gnome.Shell', 'org.gnome.Shell.Extensions',
        'ExtensionStateChanged', '/org/gnome/Shell', null, Gio.DBusSignalFlags.NONE, refresh);
    window.connect('close-request', () => {
        Gio.DBus.session.signal_unsubscribe(sub);
        return false;
    });
    refresh();
    return [status, toggle];
}

function islandPage(window, settings) {
    const page = new Adw.PreferencesPage({title: 'Island', icon_name: 'preferences-system-symbolic'});
    const top = new Adw.PreferencesGroup();
    (onCutefish ? standaloneRows(window, settings) : gnomeRows(window)).forEach(row => top.add(row));
    page.add(top);

    const row = updateRow(window, HERE, 'Htnameh50959/CustomIsland-for-laptop', 'custom-island', () => {
        // The new version's own app
        Gio.Subprocess.new(['sh', '-c', 'sleep 1; exec custom-island'], Gio.SubprocessFlags.NONE);
        window.close();
    });
    if (row) {
        const group = new Adw.PreferencesGroup({title: 'Updates'});
        group.add(row);
        page.add(group);
    }

    const remove = new Gtk.Button({
        label: 'Uninstall…', halign: Gtk.Align.CENTER, margin_top: 12,
        css_classes: ['destructive-action', 'pill'],
    });
    remove.connect('clicked', () => uninstall(window));
    const bottom = new Adw.PreferencesGroup();
    bottom.add(remove);
    page.add(bottom);
    return page;
}

const app = new Adw.Application({application_id: APP_ID});
app.connect('activate', () => {
    let window = app.active_window;
    if (!window) {
        window = new Adw.PreferencesWindow({application: app, title: 'Custom Island', icon_name: APP_ID});
        const settings = islandSettings();
        window.add(islandPage(window, settings));
        addSettingsPages(window, settings, metadata, onCutefish);
        window.set_default_size(720, 760); // room for the names of all four pages
    }
    window.present();
});
app.run([programInvocationName, ...ARGV]);
