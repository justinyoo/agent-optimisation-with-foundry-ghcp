# Contributing

Thanks for helping improve this workshop. You can report a problem, suggest an improvement, or send a pull request.

## Before you start

- Read the [Code of Conduct](CODE_OF_CONDUCT.md). It applies to issues, pull requests, and every other space in this repository.
- To report a security vulnerability, follow [SECURITY.md](SECURITY.md). Don't open a public issue.
- Check the [troubleshooting guide](docs/troubleshooting.md) and the [existing issues](https://github.com/justinyoo/agent-optimisation-with-foundry-ghcp/issues) first. Your problem may already have a fix.
- For a larger change, open an issue to discuss it before you start.

## Set up

Install the tools listed under [Prerequisites](README.md#-prerequisites), or open the repository in GitHub Codespaces or the Dev Container, which include them. Then check that everything builds and passes:

```bash
# zsh/bash
./scripts/01-validate.sh
```

```powershell
# PowerShell
./scripts/01-validate.ps1
```

`01-validate` checks the tools, configuration, repository layout, question sets, and fixtures, builds the solution, runs the tests, and checks the bash, PowerShell, and Bicep files. It doesn't create Azure resources. To run only the tests:

```bash
# zsh/bash
dotnet test --solution ContosoTravel.slnx
```

```powershell
# PowerShell
dotnet test --solution ContosoTravel.slnx
```

If your change affects a workshop step, also run that step against your own Azure subscription. The [instructions](instructions/README.md) cover every step, and `./scripts/12-teardown.sh` (`./scripts/12-teardown.ps1`) deletes the resources afterward.

## Make your change

- Create a branch from `main` with a short, descriptive name, such as `fix/teardown-retry` or `docs/korean-guide`.
- Keep each pull request to one change.
- Write commit subjects in the imperative mood, without a type prefix. For example: `Add Korean translations of the workshop docs`.

`01-validate` also enforces these conventions:

- Every step and azd hook has both a bash script (`.sh`) and a PowerShell script (`.ps1`). Change both.
- Bash scripts run on macOS's bash 3.2, so they don't use bash 4 features, GNU-only options, `jq`, Python, `sha256sum`, or `realpath`. Use `az --query` or an app in [`src/scripts/`](src/scripts/) instead.
- Every `.sh` file except `scripts/_common.sh` is executable in git. On Windows, stage new scripts with `git add --chmod=+x`.
- Every PowerShell script starts with `#Requires -Version 7.6`.

## Update the docs

- Show commands as `./scripts/NN-*.sh` and `./scripts/NN-*.ps1`. Start every `bash` code block with `# zsh/bash` and every `powershell` code block with `# PowerShell`.
- `README.md`, `instructions/README.md`, `instructions/facilitator-notes.md`, and `docs/troubleshooting.md` have Korean translations next to them (`*.ko.md`). When you change one of these English docs, update its Korean version too, or say in the pull request that the translation still needs an update. [`localizations/ko-kr/.localization-state.json`](localizations/ko-kr/.localization-state.json) records the English commit that each translation matches.
- The [workshop website](site/README.md) renders these eight files as they are. Keep the act and step heading formats, follow each `bash` block with its `powershell` block, and keep each translation's headings in the same order as the English doc. To preview your change on the site, run `npm ci` and `npm run dev` in `site/`.

## Open a pull request

Fill in the pull request template, and make sure `01-validate` reports `Local validation: READY`. CI runs the build, the tests, and `01-validate` on Linux, macOS, and Windows, and builds and checks the website when your change touches its pages or `site/`. CODEOWNERS requests a review from the maintainer.

## License

By contributing, you agree that your contributions are licensed under the same licenses as this repository: code under the [MIT License](LICENSE) and documentation under the [Creative Commons Attribution-ShareAlike 4.0 International License](LICENSE-DOCS).
