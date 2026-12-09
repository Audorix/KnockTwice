// The app reuses the web app's translated error messages (web/apps/chat-web/src/i18n/locales), so
// Metro also watches that folder. Contract types are imported with `import type` and need nothing.
const path = require('path');
const { getDefaultConfig } = require('expo/metro-config');

const config = getDefaultConfig(__dirname);
config.watchFolders = [...(config.watchFolders ?? []), path.resolve(__dirname, '../web/apps/chat-web/src/i18n/locales')];

module.exports = config;
