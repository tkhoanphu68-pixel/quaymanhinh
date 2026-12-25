# Featured releases — ScreenRec 3.0 series

Normal releases need only `ScreenRec-Setup.exe`, exactly as before. ScreenRec checks the latest stable release of `tkhoanphu68-pixel/quaymanhinh`. The featured card is **hidden** for the currently installed version, normal patches, missing files, invalid XML or an invalid thumbnail. Nothing extra is downloaded when the pair is absent.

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

The card uses the app's existing accent and a cropped right-side thumbnail. The XML does not modify arbitrary UI or executable behavior. The helper service runs asynchronously only when a newer release has both asset names; it is not an installed Windows service. It caches the current successfully fetched pair in memory. If a file is invalid or unavailable the normal update interface remains available; releases advertising both assets are opt-in even when automatic routine updates are on.

The app normally checks on launch, on the Check for updates button and every 30 minutes while running. A newly attached pair is detected on the next successful check. Installation still waits until recording and finalization are idle. The optional assets are size-limited; where GitHub publishes asset SHA-256 digests, downloads are checked against them.

## Verify

1. Release without the pair: no feature card.
2. Newer release with a valid pair: card appears; buttons act on that same release.
3. Wrong/missing XML or corrupt image: standard update controls remain.
4. Dismiss (if configured): card collapses; install button remains.
5. Current or older release: no promotion.
6. Open **Settings > About**: actual assembly version, developer, platform, description and project link.
