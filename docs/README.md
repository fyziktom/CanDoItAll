# Documentation

This directory contains durable engineering documentation for the application. Product
positioning and general information belong on [aicandoitall.com](https://aicandoitall.com).
Source code, project files, runtime composition, endpoint mapping, and migrations remain
authoritative.

## Architecture

- [Architecture overview](architecture/overview.md)
- [Storage, paths, and host portability](architecture/storage-and-path-portability.md)
- [Runtime execution and shell portability](architecture/runtime-execution-portability.md)
- [Internal communication](architecture/internal-communication.md)
- [Module map](architecture/modules.md)
- [Agent output contracts](agent-output-contracts.md)
- [Agent runtime tool surface](agent-runtime-tool-surface.md)
- [PostgreSQL runtime canonicality](postgresql-runtime-canonicality.md)

## Product and UX

- [Product, domain, and UX reconstruction](design/README.md)

## Development And Operations

- [0.6.3-beta.1 release notes and upgrade checklist](operations/0.6.3-beta.1.md)
- [0.6.2-beta.1 voice settings and database upgrade](operations/0.6.2-beta.1.md)
- [0.6.1-beta.1 release notes and upgrade checklist](operations/0.6.1-beta.1.md)
- [Installing instances on Windows, Linux, and macOS](operations/installing-instances.md)
- [Development runtime](development-runtime.md)
- [Headless Web host operations](operations/headless-web-host.md)
- [Installed Windows web app](operations/installed-web-app.md)
- [Testing](testing.md)
- [Secure configuration](secure-configuration.md)
- [Container operations](operations/containers.md)
- [Podman on macOS source development](operations/podman-macos-development.md)
- [Development PostgreSQL backup and restore](operations/backup-and-restore.md)
- [Process agent operator runbook](process-agent-operator-runbook.md)

## Integration Contracts

- [API control plane](api-control-plane.md)
- [LLM Chats product and API](llm-chats-api.md)
- [Voice defaults, recording, live transcription and speech API](agent-voice-api.md)
- [CRM/HR API](crm-hr-api.md)
- [OAuth email plugins](oauth-email-plugins.md)
- [Provider capability and pricing](provider-capability-and-pricing.md)
- [Remote instances and shared definitions](architecture/remote-instance-connections.md#operator-steps)
- [Shared providers](shared-providers.md)
- [Provider request history](provider-request-history.md)
- [Memory providers](memory-providers/README.md)
- [Shared UI component boundary](ui-shared-components/README.md)
- [Collaboration UI boundary](architecture/collaboration-ui-boundary.md)
- [UI support scope](ui-support-scope.md)

Project-level navigation begins at [`src/README.md`](../src/README.md). Repository policy
is defined in [`CONTRIBUTING.md`](../CONTRIBUTING.md),
[`SECURITY.md`](../SECURITY.md), and [`LICENSE`](../LICENSE).
