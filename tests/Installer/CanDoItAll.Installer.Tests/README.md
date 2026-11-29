# Installer integrity tests

These [focused tests](InstallerIntegrityTests.cs) verify manifest path rules, case collisions, modified or unexpected payload files, strict request decoding and durable metadata replacement. They use temporary files and exercise the portable installer core independently of WebView2 and PostgreSQL.

The [installer test runner](../../../tools/installer/Test-WindowsInstallerProjects.ps1) checks the discovered selection before execution. The separate [candidate verifier](../../../tools/installer/Test-WindowsCandidate.ps1) validates the packaged binaries and can install the real Windows setup.
