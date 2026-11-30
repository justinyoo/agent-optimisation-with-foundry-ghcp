using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Returns the structured truth for a demo receipt and flags non-reimbursable lines.
/// </summary>
/// <remarks>
/// Port of <c>src/agent/tools/receipts.py</c>. Each demo receipt image has a pre-scored JSON fixture; the tool returns
/// it with <c>policy_flagged_lines</c> from <see cref="PolicyEngine.CheckExpenseLine"/>, keeping the hard gate in one
/// place. Unlike the Python tool, only files directly in <c>receipts/</c> are read, so an id such as
/// <c>../policy/rules</c> cannot reach other JSON files; every real receipt id behaves the same.
/// </remarks>
public sealed class ReceiptTools(FixtureStore store)
{
    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Returns the receipt JSON by fixture id, or by the stem of an image path such as <c>receipts/REC-001.png</c>.</summary>
    public JsonObject ExtractReceipt(string? receiptId = null, string? imagePath = null)
    {
        var resolvedId = !string.IsNullOrEmpty(receiptId) ? receiptId
            : !string.IsNullOrEmpty(imagePath) ? PyText.PosixStem(imagePath)
            : null;
        if (string.IsNullOrEmpty(resolvedId))
        {
            return new JsonObject { ["error"] = "receipt_id or image_path required" };
        }

        var directory = Path.GetFullPath(Path.Combine(_store.Root, "receipts"));
        var expected = Path.GetFullPath(Path.Combine(directory, resolvedId + ".json"));
        if (!string.Equals(Path.GetDirectoryName(expected), directory, StringComparison.Ordinal) || !File.Exists(expected))
        {
            return new JsonObject { ["error"] = $"no fixture for {resolvedId}" };
        }

        var receipt = _store.LoadJson(Path.Combine("receipts", resolvedId + ".json"));
        var data = Py.ToObject(receipt);
        var flagged = new JsonArray();
        if (Py.TryGet(receipt, "line_items", out var lineItems))
        {
            foreach (var lineItem in lineItems.EnumerateArray())
            {
                foreach (var decision in PolicyEngine.CheckExpenseLine(lineItem))
                {
                    if (!decision.Allowed)
                    {
                        var entry = new JsonObject
                        {
                            ["line"] = Py.TryGet(lineItem, "description", out var description) ? Py.ToNode(description) : null,
                        };
                        foreach (var (key, value) in decision.ToJson())
                        {
                            entry[key] = value?.DeepClone();
                        }

                        flagged.Append(entry);
                    }
                }
            }
        }

        data["policy_flagged_lines"] = flagged;
        return data;
    }
}
