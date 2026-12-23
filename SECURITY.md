# Security

Please report security problems privately: open the repository's **Security** tab and choose **Report a vulnerability**. Don't open a public issue for them.

Say which version you used, what an attacker could do, and how to reproduce it. Leave out private stream addresses and tokens.

Only the latest version on `master` gets fixes.

## Known limits

These are deliberate and described in the [README](README.md):

- Video relayed through the PC, and the player sent as video, cross the local network without encryption. The relay answers only the chosen TV.
- `http://` streams are unencrypted.
- Cast devices are checked against Google's Cast root certificates, but revocation lists aren't.
