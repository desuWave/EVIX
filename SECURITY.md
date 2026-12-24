# Security

EVIX is an experimental computational environment.

## Security boundaries

Component leases protect cooperating EVIX operations
against premature package removal.

They do not isolate arbitrary processes sharing the
same Android application UID.

Package integrity verification does not by itself
establish the trustworthiness of executable code.

Only trusted packages should be executed.

## Development signing

Development signing credentials must not be published.

The development signing certificate does not establish
independent production security certification.

## Vulnerability reporting

Do not publish private keys, credentials or sensitive
exploit details in public issues.

A dedicated reporting channel should be established
when the public repository is configured.

## EVS, APK management and backups

EVS is not a sandbox. Execute only trusted scripts; allowed commands can change application-owned data. Finalization is not guaranteed after forced termination or power loss.

EV.APT structural validation is not cryptographic signature verification; the qualified build uses apksigner. Android controls installation authorization. HOME exports can contain private data. Never publish recovery archives, signing keys, SSH keys, credentials or private logs. Archive integrity is not proof of full restoration.
