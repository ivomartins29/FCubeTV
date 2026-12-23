# Contributing

## Issues

Say which version of FCube TV (shown under **About** on the **Source** screen) and Windows you use, what you did, and what happened instead of what you expected. For casting problems, `%APPDATA%\FCubeTV\cast.log` helps; it names your TV and the servers you cast from, so check it before you attach it.

Don't post links to streams, channel lists or schedules, except public test streams. Requests to add sources will be closed.

## Pull requests

1. Build with `dotnet build FCubeTV.csproj -c Release`. It should give no warnings.
2. Try the change in the app; there are no automated tests yet.
3. Keep each pull request to one change, and update the README if the app behaves differently.

## Updating the player libraries

`Assets/Player` holds unmodified copies of these files. To update one, replace it with the same file from the new version, and update this table and `THIRD-PARTY-NOTICES.txt`:

| File | npm package | SHA-384 |
|---|---|---|
| `hls.min.js` | `hls.js@1.7.5`, `dist/hls.min.js` | `OYXwUsBNRex9vwWB4Qxhv5BJQXmysScivKT6Q/AC3xiCOcczxtUcVMrTZ4DbM7M2` |
| `dash.all.min.js` | `dashjs@5.3.0`, `dist/modern/umd/dash.all.min.js` | `zJdwI0qToBQJPUcEHqnveWGDxsPJoRq2tZW+SlOnDIWJHSaTxGGWj511YXK2U1li` |

```bash
openssl dgst -sha384 -binary Assets/Player/hls.min.js | openssl base64 -A
```
