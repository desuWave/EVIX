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
