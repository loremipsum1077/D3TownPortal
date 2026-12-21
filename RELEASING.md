# Windows releases

[Windows packages](.github/workflows/windows.yml) checks the packaging scripts, app version and bundled sample catalog on pull requests, pushes to main, manual runs and version tags. Source checks can run independently while Sanctuary is in development.

## Enable Windows builds

Development builds default to D3Sanctuary commit `db56b616afbde663bb912fae97278e835961f7bd`. To override it, set **SANCTUARY_SHA** to a full 40-character commit in the same owner’s public D3Sanctuary repository. A manual run can test a candidate SHA. The selected build must include the native `d3sanctuary` target and report `nativeData: true` from `doctor`. Release tags require an explicit repository pin and the update public key.

Windows builds run `Build.ps1 -Test` with .NET 10 and the pinned sibling checkout, including the automated tests and an offline package smoke test. The optional interactive Windows tray test remains local. CI artifacts expire after seven days. Ordinary builds use a disposable development key. Use the signed draft assets for distribution.

## Configure releases

1. Keep a dedicated RSA signing key of at least 3072 bits offline with a secure backup. Keep the local development key separate. Existing installations trust the public key embedded at build time.
2. Set the repository variable **TOWNPORTAL_UPDATE_PUBLIC_KEY** to the base64 DER SubjectPublicKeyInfo for the release key.
3. Create the **release** environment and set **TOWNPORTAL_SIGNING_KEY** there as a secret containing base64 DER PKCS#8 private key bytes. Restrict release tags and enable reviewer approval where supported. Only the manifest signing step receives the secret.
4. Leave **TOWNPORTAL_UPDATE_FEED** unset for private distribution. Use **Choose update folder** with the downloaded executable and manifest. For a public release channel, set this variable to a direct HTTPS directory or the repository's `https://github.com/OWNER/REPO/releases/latest/download/` address. The app sends no GitHub credentials. Draft releases are unavailable to the public feed.

## Prepare a release

Change the version in `src/TownPortal.csproj` and `Build.ps1` together. Review the pinned dependency, test on main and push a matching tag such as `v0.1.4` when ready. Mismatched tags or missing release configuration fail the run.

The tag build embeds the public key and optional feed, then passes the verified application to a separate signing job. A fresh runner verifies the signed manifest using the app and produces SHA256SUMS. The final job alone has repository write permission. It checks the hashes and creates a draft with D3TownPortal.exe, update.json and SHA256SUMS. Review the notes and test a local upgrade before publishing. Publishing is manual.

For offline development, run `./Build.ps1 -Test` with the local sibling checkout. The three files under `dist` use the development key unless a separate signing key is provided. Avoid distributing private keys, the entire dist directory or local workspaces.
