# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| `1.0.x` | ✅ Yes |

## Security Architecture

Fleck is designed to be minimal, transparent, and verifiable:

- **100% offline** — zero network requests, telemetry, analytics, or background updaters.
- **Zero embedded DLL payloads / zero dynamic `Assembly.Load`** — built directly against native Windows Core Audio (`WASAPI` loopback) with zero third-party runtime dependencies.
- **Zero screen capture or keylogging APIs** — captures system playback audio only while you actively click to record.
- **Reproducible cloud builds** — official releases are compiled directly from this public repository on GitHub Actions with `SHA256SUMS.txt`.

## Reporting a Vulnerability

If you discover a security issue or bug, please open a private report using GitHub's **[Report a vulnerability](https://github.com/egeg-en/fleck/security/advisories/new)** button or open a GitHub Issue.

Fleck is provided under the [MIT License](LICENSE).
