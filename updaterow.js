// The app's row for updates: which version this is, a newer one if GitHub has it, and a
// button that installs it. Looks by itself once a day, when the app opens.
import Adw from 'gi://Adw?version=1';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Gtk from 'gi://Gtk?version=4.0';

const DAY = 24 * 3600;

/** Null when this isn't the package (there's no VERSION file then). */
export function updateRow(window, here, repo, name, restart) {
    let version;
    try {
        version = new TextDecoder().decode(here.get_child('VERSION').load_contents(null)[1]).trim();
    } catch {
        return null;
    }
    const row = new Adw.ActionRow({title: `Version ${version}`, use_markup: false,
        subtitle: 'Asks GitHub for a newer one once a day, when this window opens'});
    const button = new Gtk.Button({label: 'Check for updates', valign: Gtk.Align.CENTER, css_classes: ['flat']});
    row.add_suffix(button);
    let found = null;

    const run = (what, done) => {
        button.sensitive = false;
        const process = Gio.Subprocess.new(['/usr/bin/python3', '-I', here.get_child('updates.py').get_path(), repo, name, what],
            Gio.SubprocessFlags.STDOUT_PIPE | Gio.SubprocessFlags.STDERR_PIPE);
        process.communicate_utf8_async(null, null, (_p, result) => {
            const [, out, problem] = process.communicate_utf8_finish(result);
            button.sensitive = true;
            done(process.get_successful(), out, problem.trim().split('\n').at(-1));
        });
    };
    const stamp = Gio.File.new_for_path(GLib.build_filenamev([GLib.get_user_state_dir(), name, 'update-checked']));
    const check = asked => run('check', (ok, out, problem) => {
        if (!ok) {
            if (asked)
                row.subtitle = `Couldn’t ask GitHub: ${problem}`;
            return;
        }
        GLib.mkdir_with_parents(stamp.get_parent().get_path(), 0o700);
        const answer = JSON.parse(out);
        // The version found is kept, so it's still offered the next time the window opens today
        GLib.file_set_contents(stamp.get_path(), out);
        show(answer, asked);
    });
    const show = (answer, asked) => {
        found = answer.version ? answer : null;
        if (found) {
            row.title = `Version ${found.version} is available`;
            row.subtitle = `You have ${version}`;
            button.label = 'Update…';
            button.css_classes = ['suggested-action'];
        } else if (asked) {
            row.subtitle = 'This is the newest version';
        }
    };
    const install = () => {
        const ask = new Adw.AlertDialog({heading: `Update to ${found.version}?`,
            body: `${found.notes}\n\nIt asks for your password, then this window opens again.`.trim()});
        ask.add_response('later', 'Later');
        ask.add_response('go', 'Update');
        ask.set_response_appearance('go', Adw.ResponseAppearance.SUGGESTED);
        ask.set_default_response('go');
        ask.connect('response', (_d, answer) => {
            if (answer !== 'go')
                return;
            row.subtitle = 'Downloading and installing…';
            run('install', (ok, _out, problem) => {
                if (ok) {
                    stamp.delete(null);
                    restart();
                } else {
                    row.subtitle = `Not updated: ${problem}`;
                }
            });
        });
        ask.present(window);
    };
    button.connect('clicked', () => found ? install() : check(true));

    let last = 0, saved = {};
    try {
        last = stamp.query_info('time::modified', 0, null).get_modification_date_time().to_unix();
        saved = JSON.parse(new TextDecoder().decode(stamp.load_contents(null)[1]));
    } catch {
        // never looked yet
    }
    const age = Date.now() / 1000 - last;
    if (age >= 0 && age < DAY) {
        if (saved.version && saved.version !== version)
            show(saved, false);
    } else {
        check(false);
    }
    return row;
}
