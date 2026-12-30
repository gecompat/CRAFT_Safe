# CRAFT Safe

CRAFT Safe is a planned optional vault for people who need to store and retrieve highly sensitive personal information, such as passwords. It is part of the [CRAFT Universe](https://github.com/gecompat/CRAFT#craft-universe). CRAFT provides shared identity services, while Safe is responsible for vault storage, authorized retrieval, and recovery.

## How a protected retrieval would work

Suppose you need the password for a fictional account. You open the protected CRAFT client and authorize that specific retrieval. CRAFT provides your identity, and the client checks your current access before showing the entry. The planned high-security workflow uses local retrieval, a protected display and no system-wide copy or external push. Any later copy option needs its own protection checks.

Vault contents stay out of language models. The Model Context Protocol (MCP) returns no vault contents, search results, or indication that a record exists. The design calls for the application to encrypt vault contents before storing them in SQL Server. Recovery planning covers key custody and device enrollment, including how restoring an older backup preserves current access decisions and deletions.

## Start here

The public repository contains documentation for a planned product. There is no Safe application to install or run here. Read the [planned retrieval example](docs/PLAN.md#planned-retrieval-example) to see when the client asks for authorization and what a generic notification would reveal. Contributors can find the repository's working rules in [AGENTS.md](AGENTS.md).
