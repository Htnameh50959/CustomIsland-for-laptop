// A window that fills the screen, for tests/shell.sh.
import Gtk from 'gi://Gtk?version=4.0';
const app = new Gtk.Application({application_id: 'test.Fullscreen'});
app.connect('activate', () => {
    const w = new Gtk.ApplicationWindow({application: app, child: new Gtk.Label({label: 'A fullscreen app'})});
    w.fullscreen();
    w.present();
});
app.run([]);
