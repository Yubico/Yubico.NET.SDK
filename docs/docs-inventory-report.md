# Active Documentation Inventory

> Report-only snapshot. This file does not make staleness claims by itself; it lists signals for maintainer review.

- Generated: `2026-12-01T18:55:14Z`
- Active-doc boundary source: `dotnet toolchain.cs -- docs-list-active`
- Active documentation files: `74`
- Excluded by docs-qa boundary: `docs/archive/**`, `docs/completed/**`, `docs/plans/**`, `docs/research/**`, `docs/reviews/**`, `docs/specs/**`, `docs/templates/**`

## Summary

| Lane | Count |
| --- | ---: |
| architecture | 10 |
| module | 38 |
| other | 1 |
| root | 4 |
| top-level-docs | 17 |
| troubleshooting | 1 |
| usage | 3 |

## Inventory

| File | Lane | Lines | Last commit | Age (days) | Signals |
| --- | --- | ---: | --- | ---: | --- |
| `AGENTS.md` | root | 11 | ac36b3b74 (2026-09-05) | 87 | none |
| `CLAUDE.md` | root | 659 | faf6e751f (2026-12-01) | 0 | none |
| `docs/AI-DOCS-GUIDE.md` | top-level-docs | 380 | 0c6379aa5 (2026-12-01) | 0 | none |
| `docs/architecture/applet-public-api.md` | architecture | 108 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/architecture-docs-automation.md` | architecture | 77 | 90b918d31 (2026-07-02) | 152 | architecture lane |
| `docs/architecture/connection-ownership-and-contention.md` | architecture | 289 | d793308fc (2026-11-20) | 10 | architecture lane |
| `docs/architecture/device-discovery-guarantees.md` | architecture | 479 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/device-identity.md` | architecture | 270 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/event-driven-device-discovery.md` | architecture | 188 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/physical-device-model.md` | architecture | 336 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/raw-access-tiers.md` | architecture | 403 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/sdk-architecture-diagrams.md` | architecture | 466 | bae5f957b (2026-11-20) | 10 | architecture lane |
| `docs/architecture/webauthn-extension-processing.md` | architecture | 263 | 3b67af282 (2026-11-21) | 10 | architecture lane |
| `docs/COMMIT_GUIDELINES.md` | top-level-docs | 101 | 0c6379aa5 (2026-12-01) | 0 | none |
| `docs/CRYPTO-APIS.md` | top-level-docs | 113 | bae5f957b (2026-11-20) | 10 | none |
| `docs/CSHARP-PATTERNS.md` | top-level-docs | 315 | 2d15fa965 (2026-10-21) | 41 | none |
| `docs/DEV-GUIDE.md` | top-level-docs | 59 | 34e8726e9 (2026-10-20) | 42 | none |
| `docs/docs-inventory-report.md` | top-level-docs | 99 | f7f05f846 (2026-10-14) | 48 | none |
| `docs/linux-setup.md` | top-level-docs | 133 | bae5f957b (2026-11-20) | 10 | none |
| `docs/live-documentation-governance.md` | top-level-docs | 47 | 5d285e66a (2026-07-02) | 152 | none |
| `docs/LOGGING.md` | top-level-docs | 275 | bae5f957b (2026-11-20) | 10 | none |
| `docs/MEMORY-MANAGEMENT.md` | top-level-docs | 248 | 0c6379aa5 (2026-12-01) | 0 | none |
| `docs/NATIVE-AOT.md` | top-level-docs | 199 | bae5f957b (2026-11-20) | 10 | none |
| `docs/SDK-HOUSE-STYLE.md` | top-level-docs | 304 | ba96a512f (2026-12-01) | 0 | none |
| `docs/TESTING.md` | top-level-docs | 612 | bae5f957b (2026-11-20) | 10 | none |
| `docs/TESTING_PLATFORM_FINDINGS.md` | top-level-docs | 128 | 631e3b075 (2026-06-05) | 179 | none |
| `docs/troubleshooting/testdiscovery-findings.md` | troubleshooting | 271 | 2e6b1fbfe (2026-01-20) | 315 | last touched >=180d |
| `docs/usage/device-discovery.md` | usage | 549 | bae5f957b (2026-11-20) | 10 | none |
| `docs/usage/tlv-processing.md` | usage | 87 | bae5f957b (2026-11-20) | 10 | none |
| `docs/usage/user-interaction.md` | usage | 287 | fba8ed4e8 (2026-12-01) | 0 | none |
| `docs/v1-to-v2-comparison.md` | top-level-docs | 195 | bae5f957b (2026-11-20) | 10 | none |
| `docs/v2-highlights.md` | top-level-docs | 169 | bae5f957b (2026-11-20) | 10 | none |
| `docs/WRITING-STYLE.md` | top-level-docs | 446 | faf6e751f (2026-12-01) | 0 | none |
| `PACKAGE_README.md` | other | 21 | 842ff95ec (2026-09-14) | 78 | none |
| `README.md` | root | 100 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Core/CLAUDE.md` | module | 1012 | 6db4145cc (2026-11-30) | 1 | none |
| `src/Core/README.md` | module | 756 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Core/src/Devices/README.md` | module | 54 | bae5f957b (2026-11-20) | 10 | none |
| `src/Core/tests/CLAUDE.md` | module | 100 | bae5f957b (2026-11-20) | 10 | none |
| `src/Core/tests/Yubico.YubiKit.Core.UnitTests/BoundaryInventory/README.md` | module | 76 | d2ce122f7 (2026-11-21) | 10 | none |
| `src/Ctap2/CLAUDE.md` | module | 637 | 1e8554867 (2026-11-24) | 6 | none |
| `src/Ctap2/examples/FidoTool/README.md` | module | 244 | 393c2fef4 (2026-11-21) | 10 | none |
| `src/Ctap2/README.md` | module | 408 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Ctap2/tests/CLAUDE.md` | module | 202 | 7e12ec1ce (2026-11-21) | 10 | none |
| `src/Management/CLAUDE.md` | module | 927 | fbadda009 (2026-11-21) | 10 | none |
| `src/Management/examples/ManagementTool/README.md` | module | 155 | b91a114c2 (2026-11-21) | 10 | none |
| `src/Management/README.md` | module | 324 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Management/tests/CLAUDE.md` | module | 95 | bae5f957b (2026-11-20) | 10 | none |
| `src/Oath/CLAUDE.md` | module | 188 | bbd936004 (2026-11-21) | 10 | none |
| `src/Oath/README.md` | module | 322 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Oath/tests/CLAUDE.md` | module | 22 | 55f8d1f49 (2026-11-21) | 10 | none |
| `src/OpenPgp/CLAUDE.md` | module | 220 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/OpenPgp/README.md` | module | 565 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/OpenPgp/tests/CLAUDE.md` | module | 45 | d56795965 (2026-11-21) | 10 | none |
| `src/Piv/CLAUDE.md` | module | 282 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/Piv/examples/PivTool/README.md` | module | 161 | 73f4c6359 (2026-11-21) | 10 | none |
| `src/Piv/README.md` | module | 598 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/PublicApi/CLAUDE.md` | module | 10 | 9cc10c02c (2026-09-07) | 85 | none |
| `src/PublicApi/README.md` | module | 10 | 9cc10c02c (2026-09-07) | 85 | none |
| `src/SecurityDomain/CLAUDE.md` | module | 239 | acf31eb7f (2026-11-21) | 10 | none |
| `src/SecurityDomain/README.md` | module | 299 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/SecurityDomain/tests/CLAUDE.md` | module | 162 | acf31eb7f (2026-11-21) | 10 | none |
| `src/SecurityDomain/tests/README.md` | module | 121 | 3e19dba59 (2026-11-21) | 10 | none |
| `src/Tests.Shared/CLAUDE.md` | module | 277 | 04aab2eed (2026-11-21) | 10 | none |
| `src/Tests.Shared/README.md` | module | 338 | 04aab2eed (2026-11-21) | 10 | none |
| `src/WebAuthn/CLAUDE.md` | module | 583 | 1e8554867 (2026-11-24) | 6 | none |
| `src/WebAuthn/README.md` | module | 567 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/YubiHsm/CLAUDE.md` | module | 190 | a903bf65a (2026-11-21) | 10 | none |
| `src/YubiHsm/README.md` | module | 346 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/YubiHsm/tests/CLAUDE.md` | module | 24 | bae5f957b (2026-11-20) | 10 | none |
| `src/YubiOtp/CLAUDE.md` | module | 252 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/YubiOtp/README.md` | module | 406 | fba8ed4e8 (2026-12-01) | 0 | none |
| `src/YubiOtp/tests/CLAUDE.md` | module | 27 | bae5f957b (2026-11-20) | 10 | none |
| `TOOLCHAIN.md` | root | 539 | 47ce22c2e (2026-12-01) | 0 | none |
