# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses
[Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-09

### Added
- Assistant window (Tools > Unity Agent > Open, and a main toolbar button) that
  answers questions about the open project using Claude Code.
- Ask and Do it modes. Ask can look and select; Do it can also change files.
- Automatic background setup of Claude Code, the Unity CLI and the Unity plugin
  for Claude Code, with Authenticode signature checks.
- API key storage in Windows Credential Manager, paste or encrypted `.aikey`
  import, and key validation without spending tokens.
- Owner tools: Project Setup, Create Encrypted Key File, Diagnostics, and a
  Project Settings page.
