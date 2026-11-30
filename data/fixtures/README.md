# Deterministic travel fixtures

> **How can we demo travel planning without depending on live airline, hotel, or exchange-rate APIs?** These fictional fixtures create a small, controlled travel world. The agent can search it, apply policy, reconcile receipts, and produce evidence we can inspect and repeat.

No company, employee, merchant, inventory item, policy, or receipt in this folder is real.

[![The Travel Concierge Portal reviewing the HERO-01 request on fixture-backed travel, receipt, tool, and policy evidence](../../instructions/img/HERO-01.png)](../../instructions/img/HERO-01.png)

## 1. Contents

| Folder | Purpose |
|---|---|
| [`catalogs/`](catalogs/) | Flight, hotel, car, airport, city, and exchange-rate inventory. |
| [`employees/`](employees/) | Fictional Contoso traveler profiles. |
| [`itineraries/`](itineraries/) | Known multi-tool itinerary examples and expected policy checks. |
| [`policy/`](policy/) | Human-readable and structured Contoso travel-policy rules. |
| [`receipts/`](receipts/) | Structured receipt truth plus generated PNG images. |

The JSON files are the source of truth. Receipt PNGs are visual versions generated from the receipt JSON. The agent image copies this folder to `/app/fixtures`, and the portal image ships it next to the app for the receipt images; neither changes it.

Travel and receipt dates are fixed in the second half of 2027 so every recorded run uses the same itinerary window. Exchange rates are fixture values for repeatable calculations, not live financial rates.

## 2. Validate

From the repository root, run the fixture check from [`src/scripts/`](../../src/scripts/README.md). The command is the same in bash and PowerShell:

```bash
dotnet run --file src/scripts/validate-fixtures.cs
```

The check is read-only, and `scripts/01-validate` runs it too. It checks JSON parsing, fixed date windows, unique IDs, cross-file references, policy references, receipt arithmetic, currency conversion, and the generated receipt images.

## 3. Regenerate receipt images

Rebuild the images from the receipt JSON, then validate the result:

```bash
dotnet run --file src/scripts/generate-receipts.cs
dotnet run --file src/scripts/validate-fixtures.cs
```

Image generation is deterministic: the app draws the glyphs from the fonts in [`src/scripts/assets/fonts/`](../../src/scripts/assets/fonts/), so every operating system writes the same pixels. Keep each PNG synchronized with its corresponding JSON file.
