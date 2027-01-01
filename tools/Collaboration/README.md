# Shared conversation test host

Use this Windows launcher to test the shared Conversations UI with separate
accounts. It starts the Web executable on [loopback HTTPS](https://127.0.0.1:5242/conversations)
with a dedicated PostgreSQL 18 database on `127.0.0.1:55442`. The personal
development instance on port 5032 keeps its own data.

## Start a workspace

Use PowerShell 7.4 or later, the repository .NET SDK and a running Docker engine
with Linux containers. For the first start, supply `OPENAI_API_KEY` in the
environment of the launching shell. Requests to a configured cloud model can
incur charges. Run these commands from the repository root.

```powershell
dotnet build tools/Collaboration/SharedConversationHost.csproj -c Release
dotnet build src/App/CanDoItAll.Web/CanDoItAll.Web.csproj -c Release
./tools/Collaboration/Start-SharedConversations.ps1 -Action Start -Configuration Release
```

The launcher creates a local certificate and stores sign-in details in
`%LOCALAPPDATA%\CanDoItAll\ManualTesting\conversations\accounts.md`.
Keep this directory private. It contains credentials, signing material and
workspace state. Do not attach its contents to test reports.

Open separate browser profiles for `alice`, `boris` and `observer`. Send a
message between the first two accounts, then check what the third account can
read before and after accepting an invitation. Use `admin` for administration.
See [conversation scenarios](../../docs/architecture/collaboration-private-conversations.md)
and [API checks](../../docs/architecture/conversations-api-readiness.md).

## Stop and resume

Stop the host before rebuilding the Web executable. Keep the configuration
consistent across both builds and the launcher.

```powershell
./tools/Collaboration/Start-SharedConversations.ps1 -Action Stop -Configuration Release
```

`Stop` stops the dedicated Web process and database container. It retains the
private directory and the Docker volume `cda-private-conversations-pg18-data`.
Use `Start` again to resume, or `Restart` to relaunch the existing Web build.
If ownership checks fail or the original volume is missing, restore the matching
workspace and volume together. Automated tests use [isolated database leases](../../docs/testing.md).
