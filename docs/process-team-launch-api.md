# Process team selection over HTTP

The launch check and launch accept the same team selection. Omit `staffingMode` or send `0` for algorithmic matching. A normal check returns the proposed agent for each step without contacting HR.

To reuse a team, list ended runs with agent assignments for the process definition. Get its ID from `identity.definitionId` in `GET /api/processes/runs` or `launchPlan.definitionId` in a launch response. Omit `projectId` for organization runs. Include it for runs from the current lifetime of that project.

```http
GET /api/processes/launch/previous-teams?definitionId=7618e953-0cf0-4dc0-88ae-5abe50497779&projectId=c4f14e61-40b2-44f6-8d27-d27d49ea7505
```

Each item in `teams` has a `runId`, `endedAtUtc` and final `disposition`. Follow `nextCursor` with the same definition and project to read the next page. The list requires `api.processes.read`. It does not start a review.

For an explicit HR assessment, generate a new `callerIntentId` for the intended launch. This check can incur provider charges. The example IDs stand for values from your instance.

```http
POST /api/processes/launch/check
Content-Type: application/json

{
  "processDefinitionId": "7618e953-0cf0-4dc0-88ae-5abe50497779",
  "projectId": "c4f14e61-40b2-44f6-8d27-d27d49ea7505",
  "previousTeamRunId": "2ad3f9b5-1726-42ed-86d2-94a55eae14b8",
  "staffingMode": 1,
  "callerIntentId": "d60ca25e-33eb-43a2-948c-ba421ab138e9"
}
```

Omit `previousTeamRunId` to start from current matches. Supply a previous run with mode `0` to recheck its team algorithmically. In mode `1`, the managed HR agent assesses the readiness evidence. Inspect `launchPlan.staffingReview.executionRunId`, `reviewerAgentId` and the per-step recommendations alongside `launchPlan.steps` and `readinessFindings`.

To accept the reviewed launch, POST the same selection and intent to `/api/processes/launch`. You can include the returned `observation.admissionId` as `preparedAdmissionId`. Retain the original intent and selection on retries. Replaying a completed preparation reuses its HR review. Use `GET /api/processes/launch/intents/{callerIntentId}` to observe a saved preparation after a lost response.

| HTTP 409 error code | Next action |
| --- | --- |
| `process.staffing_review_pending` | The original review is running or its outcome is unconfirmed. Retry later with the same intent and input. |
| `process.staffing_review_failed` | The review failed. A deliberate new paid review needs a new intent. |
| `process.launch_intent_conflict` | Recover the original input and intent. Create a new intent when choosing a different team or mode. |

With API authorization enabled, both launch operations require `api.processes.execute`. Explicit HR review also requires agent execution permission (`api.agents.execute`). A missing review intent or unknown mode returns HTTP 400, and insufficient permission returns HTTP 403. A launch can return HTTP 200 with a blocked stage and readiness findings when the team cannot perform the work.
