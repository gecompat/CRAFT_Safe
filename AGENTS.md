# Working on CRAFT Safe

## Start here

- Read [README.md](README.md) and [docs/PLAN.md](docs/PLAN.md). Check the current task, its explicit authorization, the working tree and the remote state before making changes.
- Work within the assigned scope. CRAFT Coordination owns cross-project priorities, approvals, architecture decisions and formal acceptance. Use internal records only through authorized access. Report relevant progress, blockers and verified results to the Coordinator through the authorized channel.
- CRAFT Safe owns vault storage, authorized retrieval and recovery. CRAFT provides shared identity and may provide common services. Reuse shared technology through agreed interfaces. Coordinate work that affects another CRAFT repository before changing it.

## Documentation and privacy

- Write public project documentation in English. Keep the README focused on who the project is for, its current capabilities and a first useful step. Keep the roadmap, backlog, open decisions and handoff status in [docs/PLAN.md](docs/PLAN.md). Record the rationale for significant decisions within the publication scope.
- Treat this repository, its issues, pull requests, commits and metadata as public. Use synthetic data for examples and tests. Exclude real vault data, secrets, personal details, internal infrastructure and private coordination material.
- Keep vault data out of model inputs and outputs. MCP exposes no vault contents, results or indication that a record exists. Keep sensitive queries within the approved local environment. A neutral signal conveys no sensitive context or retrieval right.
- Store vault contents in SQL Server only after application-side encryption. Require separate authorization and current access checks in the protected client before display. Copying is a deliberate action. The local high-security workflow must work without external push.

## Verify and integrate

- Check changes from their normal entry point and preserve existing behavior. For documentation, verify links, examples and status against the repository. For product changes, define observable acceptance criteria and cover failure, authorization and recovery paths with synthetic cases. Verify affected behavior on Windows and Linux when applicable and report outcomes separately.
- Identify disposable test resources by run. Clean up only resources owned by the run, including after failure. Verify cleanup and preserve shared resources.
- Use a `codex/` task branch, the approved GitHub noreply identity, a draft pull request and review for public changes. Respect branch protection. Verify the integrated commit directly against remote `main`. Keep the code, documentation and planning records consistent.
- Record what was actually checked, including exclusions and blockers. Keep technical completion, integration, deployment and formal acceptance distinct. Product development, deployment and publication of additional material follow the applicable task approvals.
