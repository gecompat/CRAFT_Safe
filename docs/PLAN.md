# CRAFT Safe plan

## Current state

The [synthetic pilot source and build procedure](SYNTHETIC_PILOT.md) cover the model-free server flow and test probe. The Docker and SQL integration run and the physical device protection and recovery checks remain pending. The roadmap carries no release dates.

## Planned retrieval example

A person opens the protected CRAFT client to retrieve a fictitious account's password. The client asks them to authorize this specific retrieval before showing the entry. They can then choose to copy the value. A generic notification, if enabled, only prompts them to open CRAFT. It provides no information about the entry and grants no access. The local high-security workflow uses direct retrieval without external push.

## Roadmap and backlog

| Work | Status and next decision |
| --- | --- |
| Apply CRAFT's four protection levels | Define where requests, derived data and metadata are checked. Confirm eligible processing targets and decide how model switching works after a failure. |
| Define vault storage and recovery | Specify key custody, device enrollment and recovery. Define how restoring a backup preserves revocations, deletions and the current authorization state. |
| Outline a local pilot | Scope a protected desktop client, direct retrieval and synthetic data. Agree on positive and negative acceptance cases and the authorization needed before implementation. |
| Evaluate optional convenience features | Define when a neutral push is acceptable and which operating metadata it may expose. Evaluate a clearly marked secure CRAFT entry point for users directed away from external chats. |
| Verify the protection boundaries | Plan independent checks for push, MCP, model routing and recovery. Record the approved scope and evidence for each check. |

## CRAFT responsibilities

CRAFT Safe owns vault storage, retrieval and recovery. CRAFT provides common identity and related platform services. CRAFT Shared can provide reusable components under agreed contracts. CRAFT Archive handles documents explicitly assigned to it.
