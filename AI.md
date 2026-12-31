## AI & Development Process Disclaimer

AI coding tools were used during development strictly as supervised implementation assistants — not as an autonomous code generator. Every part of the UltimaAware MCP was architected, directed, and reviewed by the project author under a strict engineering workflow:

- **Human-led architecture and scope:** All design decisions, feature specs, tool contracts, and technical boundaries were defined by the author and broken into small, focused work chunks.

- **Agent Rules & Rules Gate MCP:** Development was governed by the author's custom rules-enforcement MCP servers (`AgentRules`). Before touching any file, the assistant was required to load the active ruleset, present a written plan and readback, and stop until the author granted explicit approval for that specific chunk.

- **Verification before acceptance:** Every change required clean builds (0 warnings, 0 errors, verified across Debug, Release, and single-file Publish), readbacks of edited files, local automated test verification (72 passing xUnit tests), live stdio server checks, and hands-on testing by the author before moving forward.
