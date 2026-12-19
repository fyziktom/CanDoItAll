# Native sessions from the .NET 10 beta

The capture program ran with SDK 10.0.405, Microsoft.Agents.AI 1.28.0 and Microsoft.Extensions.AI 10.11.0. All identifiers and operations are synthetic. The writer checks its loaded assembly and records local and service-managed history for streaming and blocking calls.

The .NET 11 reader tests each pending approval twice across a restart and checks that a refusal produces no effect. It also checks settled and ordinary sessions. The manifest covers the saved files with LF line endings.

To reproduce the capture, copy the source to a file named capture.cs outside this repository under SDK 10.0.405, then run `dotnet run --file capture.cs -- ./Native`. Generated identifiers can vary across runs.
