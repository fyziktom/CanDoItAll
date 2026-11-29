# Installer core

The wizard and recovery worker share the versioned maintenance request, plan and result types in this library. It also supplies durable metadata replacement, relative-path validation and SHA-256 inventories for staging and verifying an application release.

This project builds with the primary solution on all supported build hosts. A new platform adapter can reuse the protocol and inventory checks and provide its own process supervision, credential protection and database ownership checks. The [Windows console](../CanDoItAll.Installer.Cli/README.md) shows how those responsibilities meet.
