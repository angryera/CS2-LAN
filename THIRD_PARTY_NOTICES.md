# CS2 LAN asset and license notices

The root [MIT license](LICENSE) covers original project code and documentation only. Files imported from other sources retain their own rights and terms. Inclusion in this repository does not grant permission to reuse or redistribute those files.

## Counter-Strike 2 and Valve content

The project includes imported Counter-Strike 2 maps, models, textures, lightmaps, sky images, animations, sounds, UI imagery, and other game resources. They remain the property of Valve or the applicable rights holders and are outside the project's MIT license. The [project guide](PROJECT_GUIDE.md) describes the export process; source paths and manifests are retained alongside many imported resources. The [menu art metadata](UnityProject/Assets/Art/Menu/source.json) and [map background metadata](UnityProject/Assets/Resources/Art/MapBackgrounds/source.json) record image provenance.

This is an unofficial project. Review the applicable [Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and any other applicable terms, and obtain any rights needed before publishing or redistributing the imported content.

## SlimUI menu assets

`UnityProject/Assets/SlimUI` contains a third-party copy of SlimUI 3D Modern Menu UI. The [integration record](UnityProject/Assets/SlimUI/CS2-Integration.txt) identifies the source repository, pinned commit, original product, credits, and local changes. The copied source repository's [MIT license](UnityProject/Assets/SlimUI/SourceRepository-LICENSE.txt) is preserved as source provenance; it does not establish that the SlimUI product assets may be redistributed under MIT. The original product lists the Unity Asset Store terms.

## Barlow fonts and Unity packages

The Barlow font files under `UnityProject/Assets/Resources/Hud/Fonts` have a bundled [SIL Open Font License 1.1](UnityProject/Assets/Resources/Hud/Fonts/OFL.txt). Unity packages listed in `UnityProject/Packages/manifest.json` have their own terms and are downloaded by Unity when the project opens.
