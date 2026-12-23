# Contributing

## Issues

Say which version of FCube TV (shown under **About** on the **Source** screen) and Windows you use, what you did, and what happened instead of what you expected. For casting problems, `%APPDATA%\FCubeTV\cast.log` helps; it names your TV and the servers you cast from, so check it before you attach it.

Don't post links to streams, channel lists or schedules, except public test streams. Requests to add sources will be closed.

## Pull requests

1. Build with `dotnet build FCubeTV.csproj -c Release`. It should give no warnings.
2. Try the change in the app; there are no automated tests yet.
3. Keep each pull request to one change, and update the README if the app behaves differently.

A new version of hls.js or dash.js in `Assets/Player/hls.html` needs a new `integrity` hash:

```bash
curl -sSf <library address> | openssl dgst -sha384 -binary | openssl base64 -A
```
