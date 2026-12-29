import {ExtensionPreferences} from 'resource:///org/gnome/Shell/Extensions/js/extensions/prefs.js';

import {SCHEMA} from './keys.js';
import {addSettingsPages} from './settingsui.js';

export default class CustomIslandPrefs extends ExtensionPreferences {
    fillPreferencesWindow(window) {
        addSettingsPages(window, this.getSettings(SCHEMA), this.metadata);
    }
}
