# CRAFT Safe plan

## Current state

The project is at the planning stage. This repository provides a starting point for scoped design work. The roadmap carries no release dates or implementation commitments.

The public repository currently documents the design. It contains no runnable vault or repository license text. The project's license choice and license text remain open.

## Planned retrieval example

A person opens the protected CRAFT client to retrieve a fictitious account's password. The client asks them to authorize this specific retrieval before showing the entry. In the proposed high-security pilot, the value is displayed locally and system-wide copying is blocked. A generic notification in a separately approved convenience workflow would only prompt them to open CRAFT. It provides no information about the entry and grants no access.

The proposed notification is an optional convenience. Retrieval in either workflow uses current authorization in the protected client. Vault contents, results and record existence stay outside model context, including context prepared by a router, an external chat or another installation. Recovery must preserve revocations and deletions as well as recover authorized records.

## Roadmap and backlog

| Work | Status and next decision |
| --- | --- |
| Apply CRAFT's four protection levels | Enforce the applicable protection at each processing boundary, including derived data and metadata. Verify permitted targets and failure handling. Keep high-security vault operations within the protected local workflow. |
| Define vault storage and recovery | Specify key custody, device enrollment and recovery. Define how restoring a backup preserves revocations, deletions and the current authorization state. |
| Outline a local pilot | Scope a protected desktop client, direct retrieval and synthetic data. Agree on positive and negative acceptance cases and the authorization needed before implementation. |
| Evaluate optional convenience features | Define when a neutral push is acceptable and which operating metadata it may expose. Evaluate a clearly marked secure CRAFT entry point for users directed away from external chats. |
| Verify the protection boundaries | Plan independent checks for push, MCP, model routing and recovery. Record the approved scope and evidence for each check. |

## CRAFT responsibilities

CRAFT Safe owns vault storage, retrieval and recovery. CRAFT provides common identity and related platform services. CRAFT Shared can provide reusable components under agreed contracts. CRAFT Archive handles documents explicitly assigned to it.
