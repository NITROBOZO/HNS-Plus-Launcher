# WiiCompiled update policy

Home keeps Play available for compatible WiiCompiled releases. In WiiCompiled mode, Settings > WiiCompiled offers a manual update when a newer native build is available. Dolphin still follows the exact mod release. The launcher stores the native build's mod version separately so installing a Dolphin update cannot change the native compatibility check.

For each release.json, set WiiCompiledVersion to the latest build number and MinimumWiiCompiledVersion to the oldest build that can still play online with it. Keep the minimum unchanged for compatible improvements. Raise it when room packets, course IDs, race rules or another incompatible change would prevent multiplayer. Publish a new native build number with each breaking release.

For example, if build 6 introduces room protocol 209 and build 7 is a cosmetic update, the release feed for build 7 should include the following fields.

```json
{
  "ModVersion": "209.1",
  "WiiCompiledVersion": 7,
  "MinimumWiiCompiledVersion": 6
}
```

With this example, build 5 needs an update and build 6 can keep playing. This is a partial example, not a release manifest. For legacy feeds without a valid minimum, the launcher compares the first segment of ModVersion. For example, 208 and 208.1 share a room protocol. A newer installed native build is never forced to downgrade.
