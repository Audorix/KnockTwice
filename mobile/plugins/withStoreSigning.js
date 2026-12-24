/**
 * Release signing for the stores (Phase 75). `expo prebuild` generates android/ and ios/, so the
 * signing setup is added here instead of being edited in the generated folders.
 *
 * Android: the generated build.gradle reads the upload key from KNOCKTWICE_KEYSTORE_* when Gradle
 * runs, so no path or password is ever written to a file. Without them an APK is signed with the
 * debug key (for testing) and an app bundle, which is only useful for the Play Store, is refused.
 *
 * iOS: when KNOCKTWICE_IOS_TEAM_ID and KNOCKTWICE_IOS_PROFILE are set, the app target (and only
 * it: CocoaPods targets accept no provisioning profile) is signed by hand with that profile.
 */
const { withAppBuildGradle, withXcodeProject, IOSConfig } = require('expo/config-plugins');

const MARKER = '// knocktwice-store-signing';

const GRADLE_SIGNING = `        ${MARKER}
        if (System.getenv('KNOCKTWICE_KEYSTORE_FILE')) {
            ['KNOCKTWICE_KEYSTORE_PASSWORD', 'KNOCKTWICE_KEY_ALIAS', 'KNOCKTWICE_KEY_PASSWORD'].each { name ->
                if (!System.getenv(name)) throw new GradleException("KNOCKTWICE_KEYSTORE_FILE is set, but \${name} is not.")
            }
            release {
                storeFile file(System.getenv('KNOCKTWICE_KEYSTORE_FILE'))
                storePassword System.getenv('KNOCKTWICE_KEYSTORE_PASSWORD')
                keyAlias System.getenv('KNOCKTWICE_KEY_ALIAS')
                keyPassword System.getenv('KNOCKTWICE_KEY_PASSWORD')
            }
        }
`;

const GRADLE_GUARD = `
${MARKER}: an app bundle signed with the debug key can never be published.
gradle.taskGraph.whenReady { graph ->
    if (graph.hasTask("\${project.path}:bundleRelease") && !System.getenv('KNOCKTWICE_KEYSTORE_FILE')) {
        throw new GradleException('Set KNOCKTWICE_KEYSTORE_FILE to the upload key before building an app bundle. See docs/mobile-release.md.')
    }
}
`;

/** Adds the upload key to the generated app/build.gradle. Throws when the template changed. */
function addGradleSigning(contents) {
  if (contents.includes(MARKER)) return contents;
  const signingConfigs = /^ {4}signingConfigs \{\r?\n/m;
  const releaseSigning = /(buildTypes \{[\s\S]*?\n {8}release \{[\s\S]*?signingConfig )signingConfigs\.debug/;
  if (!signingConfigs.test(contents) || !releaseSigning.test(contents)) {
    throw new Error('withStoreSigning: the generated android/app/build.gradle no longer has the expected signing blocks. Update mobile/plugins/withStoreSigning.js.');
  }
  // Replacement functions, because the Gradle text contains "$".
  return (
    contents
      .replace(signingConfigs, (match) => match + GRADLE_SIGNING)
      .replace(releaseSigning, (_, before) => `${before}(signingConfigs.findByName('release') ?: signingConfigs.debug)`) + GRADLE_GUARD
  );
}

/** Signs the app target's Release configuration with a distribution certificate and profile. */
function addXcodeSigning(project, { teamId, profile }) {
  const [targetId, target] = IOSConfig.Target.findFirstNativeTarget(project);
  const release = IOSConfig.XcodeUtils.getBuildConfigurationsForListId(project, target.buildConfigurationList).filter(
    ([, item]) => item.name.replace(/"/g, '') === 'Release',
  );
  if (release.length === 0) throw new Error('withStoreSigning: the app target has no Release configuration.');
  for (const [, { buildSettings }] of release) {
    buildSettings.CODE_SIGN_STYLE = 'Manual';
    buildSettings.CODE_SIGN_IDENTITY = '"Apple Distribution"';
    // The template can set the identity per SDK, which would win over the line above.
    delete buildSettings['"CODE_SIGN_IDENTITY[sdk=iphoneos*]"'];
    buildSettings.DEVELOPMENT_TEAM = `"${teamId}"`;
    buildSettings.PROVISIONING_PROFILE_SPECIFIER = `"${profile}"`;
  }
  project.addTargetAttribute('DevelopmentTeam', `"${teamId}"`, { uuid: targetId });
  project.addTargetAttribute('ProvisioningStyle', 'Manual', { uuid: targetId });
  return project;
}

function withStoreSigning(config, { teamId, profile } = {}) {
  config = withAppBuildGradle(config, (mod) => {
    mod.modResults.contents = addGradleSigning(mod.modResults.contents);
    return mod;
  });
  if (!teamId && !profile) return config;
  if (!teamId || !profile) throw new Error('Set both KNOCKTWICE_IOS_TEAM_ID and KNOCKTWICE_IOS_PROFILE, or neither.');
  if (/["\\\r\n]/.test(teamId + profile)) throw new Error('The Apple team id and profile name cannot contain quotes, backslashes or line breaks.');
  return withXcodeProject(config, (mod) => {
    mod.modResults = addXcodeSigning(mod.modResults, { teamId, profile });
    return mod;
  });
}

module.exports = withStoreSigning;
module.exports.addGradleSigning = addGradleSigning;
module.exports.addXcodeSigning = addXcodeSigning;
