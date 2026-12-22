# Synthetic Safe pilot

The synthetic pilot has a Safe service and a console probe. The probe encrypts its fixtures before sending them. SQL stores opaque ciphertext and the minimum identifiers required to enforce the test workflow. Recovery uses a separate offline key and a restored payload database while the current authorization and version state remains available independently.

The synthetic bearer identities, device admission and explicit test approval represent interfaces for future CRAFT identity and native desktop clients. The runner uses fictitious data and prints only case results. Hardware key custody, a protected human approval dialog, desktop isolation and physical replacement-device recovery require separate evidence on the target devices.

## Build and export locally

Use PowerShell, Python 3.11 or later, the SDK selected in `global.json`, the local Docker Desktop Linux image store and the AMD64 ASP.NET runtime base pinned in the Dockerfiles. Restore verifies package locks. The script compiles on the host, runs the service contract check and probe self-check on the host, assembles both images from published files and saves an image archive with a SHA-256 manifest. The two Dockerfiles contain copy and metadata instructions. Image assembly uses Docker's built-in driver. It does not execute the service, the test probe in a container, or SQL Server.

From a clean checkout in PowerShell, pass a new output directory outside the repository:

```powershell
./packaging/Build-Pilot.ps1 -OutputDirectory (Join-Path (Split-Path (Get-Location).Path) 'safe-pilot-build')
```

The manifest identifies the source commit, base image, archive checksum, image configuration IDs, target platform and local probe check. The SQL Server base is a separate pinned image. To recheck the archive checksum and image configurations without loading them, pass the output directory to `packaging/verify_archive.py`. A valid build and archive establish packaging, while integration remains pending until an approved SQL-backed run.

## Inputs for a separately approved integration run

- Use an isolated test network, a disposable SQL Server instance and two dedicated databases. The current protection state stays available when the restore database is replaced. Use the private SQL alias `safe-sql` in the test network and databases `SafeSyntheticCurrent` and `SafeSyntheticRestore`. Set the connection target to `safe-sql,1433` and use the dedicated synthetic SQL login `SafeSyntheticService` with mandatory encryption. The login can initialize the test schema and read or change rows in those two databases. It has no server-wide administration or database creation right. Certificate trust exceptions belong only to the disposable test profile.
- Supply `SAFE_SYNTHETIC_ONLY=1`, independent run-specific `SAFE_TEST_TOKEN` and `SAFE_TEST_ADMIN_TOKEN`, and the two scoped connection strings `SAFE_SQL_CURRENT` and `SAFE_SQL_RESTORE` to the service. Supply the synthetic marker, both probe tokens and `SAFE_TEST_BASE_URL` to the probe. Do not copy tokens or connection strings into manifests, images or results.
- The probe enables HTTP checks only with `--e2e` and the isolated URL `http://safe-service:8080/`. It sequences fake device authorization, encrypted write and reads, revocation and logical recovery with fresh test device state. Keep the affected data, service, network and images attributable to a run ID. Use the documented limits and remove only resources owned by the run after the approved test.

The local self-check and any simulated decision or identity must be reported separately from SQL integration and physical-device tests. This project has no model, MCP, Push or mobile path in the synthetic pilot.
