# RiseUp engineering skills

The repository includes 25 engineering and practicum skills alongside the existing design skills. Codex discovers their `SKILL.md` files under `.agents/skills`. [AGENTS.md](../AGENTS.md) maps common tasks to the ten custom RiseUp skills. Start a new Codex session in a trusted checkout containing these files to refresh discovery. Skill installation makes guidance available. It does not run a project audit or change the application.

## Examples

- `$riseup-product-audit Check FR-097 and FR-099 against the actual chat forms, download rules and tests.`
- `$riseup-business-logic Compare the request inbox and Pitch Studio at the 14-day deadline with the worker delayed.`
- `$riseup-functional-testing Run the founder and investor desktop journey on an isolated demo. Report the SQL provider and skips.`
- `$riseup-practicum-documentation Draw an ERD of requests, connections and conversations. Cite the EF configurations.`

For a read-only inventory use Python 3 from the repository root.

```sh
python3 .agents/skills/riseup-product-audit/register.py
python3 .agents/skills/riseup-product-audit/register.py --open
python3 .agents/skills/riseup-product-audit/register.py FR-071 FR-074 UR-11
```

The helper reads current IDs and historical labels from the requirements register. Use live checks to establish present behavior.

## Upstream sources

| Source and pinned revision | Installed skills |
|---|---|
| [dotnet/skills](https://github.com/dotnet/skills/tree/33c0c744b09ba5c8c0f73b0ec12cbedbc8806412/plugins) | `csharp-expert`, `csharp-refactoring`, `optimizing-ef-core-queries`, `dotnet-webapi`, `dotnet-testability`, `test-authoring`, `test-review`, `test-evidence`, `dotnet-test-runner` |
| [obra/superpowers](https://github.com/obra/superpowers/tree/522986dabe61efd8bee711a6ffe30df679cf6195/skills) | `brainstorming`, `writing-plans`, `executing-plans`, `systematic-debugging`, `test-driven-development`, `verification-before-completion` |

Each upstream skill includes its MIT license. The sibling `subagent-driven-development/scripts` directory contains shared Bash helpers required by `executing-plans`. It has no skill entry point. Upstream references to other plugins and workflows are optional. Some helpers need Bash, Python or PowerShell. Use only the tools suited to the requested task and platform.

## Context7

[Context7 MCP](https://github.com/upstash/context7) is configured in [the project config](../.codex/config.toml). From a trusted Git checkout, Codex starts the local server with Node.js. The first start installs the locked dependencies inside `tools/context7` using npm with lifecycle scripts disabled. Git, Node.js 24 and npm are the tested setup. Registry access is needed on first use. Documentation lookups need network access and can be rate limited. The .NET build and the skills work independently of Context7.

```sh
codex mcp get context7
node tools/context7/check.mjs
```

The check initializes the local server and verifies discovery of `resolve-library-id` and `query-docs`. To check live access, ask Context7 how Entity Framework Core implements `AsNoTracking`. Only send generic public documentation queries. If an API key is required, use the environment's secure `CONTEXT7_API_KEY` setting. Keep keys out of Git and chat.

To update the pinned server, change the exact dependency and lockfile together using npm. Run `npm ci --ignore-scripts --prefix tools/context7`, repeat discovery and inspect the dependency audit before committing.
