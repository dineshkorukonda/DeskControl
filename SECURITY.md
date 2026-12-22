# Security policy

Security fixes target the latest stable release. Older releases are provided for reference.

## Report privately

[Report a vulnerability on GitHub](https://github.com/dineshkorukonda/DeskControl/security/advisories/new). Include the affected version, Windows build, prerequisites, impact and minimal steps to reproduce. Use synthetic data when possible. Keep sensitive details out of public issues and pull requests.

Remove usernames, hardware identifiers, device names, tokens and local paths. Never attach audio or camera footage. If private reporting is unavailable, open an issue requesting a private contact channel without disclosing the vulnerability.

## Installation and trust

Download the portable ZIP from the [official releases](https://github.com/dineshkorukonda/DeskControl/releases). DeskControl is unsigned. Checking the SHA-256 digest detects corruption but cannot authenticate the publisher. Run as a standard user.

The optional taskbar feature launches a bundled, separate copy of TranslucentTB that integrates with Explorer. You can leave taskbar styling disabled. The packaging script verifies pinned archives before bundling them. Report DeskControl integration problems here and upstream issues to the [TranslucentTB project](https://github.com/TranslucentTB/TranslucentTB/security).
