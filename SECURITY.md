# Security

## Reporting a vulnerability

Please do not open a public issue. Use **[Report a vulnerability](https://github.com/sameturesin/VeloMediator/security/advisories/new)** on the Security tab of this repository. Only the maintainers can read the report.

Useful in a report: the version, a small program that shows the problem, and what an attacker could gain.

We aim to answer within 7 days. When a problem is confirmed, we publish a fixed version together with a security advisory and, if you agree, name you in it.

## Supported versions

Fixes go into the latest minor version of the latest major version. While there is only a preview, fixes go into the next preview.

## What the library does and does not do

- It never writes the content of messages, or the text of exceptions, to traces and metrics.
- It opens no network connection and collects no usage data.
- It does not validate or authorize messages on its own. That is the work of your behaviors.
- Packages are published by a GitHub workflow with a key that lives for a short time. Each package contains a list of its components (SPDX), and its build provenance is attested by GitHub: `gh attestation verify <package> --repo sameturesin/VeloMediator`.
