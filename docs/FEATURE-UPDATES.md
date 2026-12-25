# Featured releases — ScreenRec 3.x series

The build publishes `ScreenRec-Setup.exe` and a generated `update.json` manifest for every release. Older releases without `update.json` remain supported. ScreenRec checks the latest stable release of `tkhoanphu68-pixel/quaymanhinh`. The featured card is **hidden** for the currently installed version, normal patches, missing files, invalid XML or an invalid thumbnail. If the pair is absent, only small metadata or asset-existence headers are fetched; no thumbnail or XML body is downloaded.

## Promote a future release

In the GitHub release's **Assets** (not the source archive), attach both:

| File | Contents |
| --- | --- |
| `thumbnail.tbn` | An ordinary PNG or JPEG image renamed to this exact filename. Recommended 1000×600. Maximum 2048×2048, 4 MiB. |
| `page.xml` | UTF-8 XML, schema version 1, maximum 32 KiB. |
| `ScreenRec-Setup.exe` | The existing, normal ScreenRec installer; the card can never supply a different executable. |

You can attach the first two assets manually to the release. Alternatively, put both files in `release-assets/` at the repository root **before building the promoted release**. GitHub Actions includes the pair if both exist and the optional version in the XML matches the generated release version. A mismatch or incomplete pair is skipped. Remove the pair for later routine releases (or keep the exact target version in the XML so it is skipped).

Copy `docs/page.example.xml` and change the version and text:

```xml
<?xml version="1.0" encoding="utf-8"?>
<featureUpdate schemaVersion="1" version="4.0.0">
  <title>ScreenRec 4.0 is ready</title>
  <description>Discover the new recording features and performance improvements.</description>
  <primary label="Download and install" action="install" />
  <secondary label="Release notes" action="details" />
</featureUpdate>
```

- `version`: optional; if supplied it must exactly match the release tag's numeric version (e.g. `4.0.0`). Use it for one specific release.
- `title`: required, max 64 characters.
- `description`: required, max 180 characters. Keep text short for the compact UI.
- `primary`: optional; action must be `install` (downloads the installer belonging to this release), label max 28 characters.
- `secondary`: optional; action `details` opens that release on GitHub; or use `action="dismiss" label="Not now"` to collapse the feature card for this version until the app is restarted. The standard install button remains available. Label max 23 characters.
- No external URL, custom executable, HTML, JavaScript, arbitrary command, nested markup or XML DTD is supported. Unknown fields are rejected.

The card uses a navy surface, a larger cropped right-side thumbnail and the app’s existing accent on its action button. Update status and actions sit below it. The XML does not modify arbitrary UI or executable behavior. The helper service runs asynchronously only when a newer release has both asset names; it is not an installed Windows service. It caches the current successfully fetched pair in memory. If a file is invalid or unavailable the normal update interface remains available; releases advertising both assets are opt-in even when automatic routine updates are on.

The app normally checks on launch, on the Check for updates button and every 30 minutes while running. A newly attached pair is detected on the next successful network check, including after publication. Results are cached for 45 seconds; repeated clicks within that window reuse the last successful check. GitHub throttling respects retry headers instead of repeatedly requesting the same URL. Installation still waits until recording and finalization are idle. The optional assets are size-limited; when the generated release manifest includes SHA-256 digests, downloaded assets are checked against them. Older assets and manually attached files may not have checksums.

## How the update check works

The workflow creates `update.json` after packaging/signing, using the exact release tag, asset names, sizes, and SHA-256 digests. The client first requests:

`https://github.com/tkhoanphu68-pixel/quaymanhinh/releases/latest/download/update.json`

If the manifest is absent, it follows GitHub's public `/releases/latest` redirect to the release tag and checks the exact asset names. This also lets manually attached feature assets be discovered. No `api.github.com` calls, tokens, or API quota usage are needed on the client. GitHub may still temporarily restrict ordinary downloads; the client reports the reason and waits before retrying.

## Verify

1. Release without the pair: no feature card.
2. Newer release with a valid pair: card appears; buttons act on that same release.
3. Wrong/missing XML or corrupt image: standard update controls remain.
4. Dismiss (if configured): card collapses; install button remains.
5. Current or older release: no promotion.
6. Open **Settings > About**: actual assembly version, developer, platform, description and project link.

## ScreenRec 3.1
The card uses a cached feathered gradient-blur transition between the image and text. The optional RELEASE-NOTES.md file is used as GitHub release notes, not as an additional required downloadable asset. Existing page.xml schema stays compatible with 3.0; the 3.1 client translates known 3.1 banner strings from its local dictionary. Future publisher-provided strings fall back to their original text.
