# Makes a stand-alone program out of settingsui.js: python3 prefs.py <repo> <out folder>
import sys, pathlib
repo, out = map(pathlib.Path, sys.argv[1:]); out.mkdir(parents=True, exist_ok=True)
s = """
import Adw from 'gi://Adw';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Gtk from 'gi://Gtk';
import {SCHEMA} from './keys.js';
import {addSettingsPages} from './settingsui.js';
"""
s += """
const [page, dark, height, act] = ARGV;
Adw.init();
Adw.StyleManager.get_default().color_scheme = dark === 'dark' ? Adw.ColorScheme.FORCE_DARK : Adw.ColorScheme.FORCE_LIGHT;
const loop = new GLib.MainLoop(null, false);
const w = new Adw.PreferencesWindow({title: 'Custom Island'});
addSettingsPages(w, new Gio.Settings({schema_id: SCHEMA}), {url: 'https://github.com/Htnameh50959/CustomIsland-for-laptop', version: 1});
w.set_default_size(620, +height);
const pages = []; const find = (x, t, a = []) => { if (x instanceof t) a.push(x); for (let c = x.get_first_child(); c; c = c.get_next_sibling()) find(c, t, a); return a; };
w.present();
GLib.timeout_add(0, 700, () => {
    const all = find(w, Adw.PreferencesPage); if (all[+page]) w.set_visible_page(all[+page]);
    if (act === 'search') { w.search_enabled = true; find(w, Gtk.ToggleButton).filter(b => b.icon_name === 'edit-find-symbolic').forEach(b => b.active = true); GLib.timeout_add(0, 400, () => { find(w, Gtk.SearchEntry).forEach(e => { e.text = 'show'; }); return false; }); }
    if (act === 'combo') find(w, Adw.ComboRow)[0].activate();
    if (act === 'reset') find(w, Gtk.Button).filter(b => b.label === 'Reset all settings')[0].emit('clicked');
    if (act === 'entry') find(w, Adw.EntryRow)[0].grab_focus();
    return false;
});
w.connect('close-request', () => { loop.quit(); return false; });
loop.run();
"""
(out / "prefs.js").write_text(s)
for name in ("keys.js", "settingsui.js"):
    (out / name).write_text((repo / name).read_text())
