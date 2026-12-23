# RiseUp frontend work

Use the relevant project skills in `.agents/skills/` for the task. Read each selected SKILL.md before applying it. Preserve existing application behavior and follow the user's design brief.

- Use `design-taste-frontend` for new interfaces, redesigns and visual critique.
- Use `image-to-code` for image-first design work. When the user supplies a screenshot to match, keep it as the primary reference.
- For visual inspiration, select relevant examples from `docs/awesome-design-md/<site>/DESIGN.md`. Treat these as reference material and preserve RiseUp branding.
- For component ideas, use the optional `twenty_first` MCP server when connected. Keep private code, credentials and user data out of external prompts. Continue with local tools when offline.
- Use `web-design-guidelines` and its bundled checklist for accessibility and UX reviews.
- Use `playwright-cli` to check changed flows at desktop and mobile widths when the app is runnable. Report any untested flows.

## Browser setup

From the repository root, run `npm ci --prefix tools/browser --ignore-scripts` on a fresh checkout. Add the local CLI to the current shell with `export PATH="$PWD/tools/browser/node_modules/.bin:$PATH"`. On Linux with system Chromium, run `playwright-cli --config=tools/browser/chromium.json open <url>`. On other machines use the default Playwright browser. Close sessions after testing.

## Optional 21st connection

The official hosted endpoint replaces Magic MCP. Open RiseUp as a trusted project for project configuration. If your client only reads user configuration, run `codex mcp add twenty_first --url https://21st.dev/api/mcp` once in that client. On a network that allows 21st.dev, run `codex mcp login twenty_first` and complete browser authorization. Keep credentials outside Git.

## Sources

- [Image to Code](https://github.com/Leonxlnx/imagegen-skills/tree/beb16b0d0f4dae9a6f5cb04ea41e97b93a54ab8e/skills/image-to-code)
- [Web Design Guidelines](https://github.com/vercel-labs/agent-skills/tree/18e8440f8e9eebe072fe1617bf19af957e942a97/skills/web-design-guidelines) by Vercel, MIT
- [Awesome Design MD](https://github.com/VoltAgent/awesome-design-md/tree/990a5dcc995de6690a4af28ad65c2cad0b2eb475/design-md) contains the 134 design references included here.
- [Playwright CLI](https://github.com/microsoft/playwright-cli) is pinned in tools/browser.
- [21st MCP](https://github.com/21st-dev/magic-mcp)
