// The request that ReconnectModal.razor.js saved before reloading the page, handed over once.
const draftKey = "contoso-travel-portal-draft";

export function takeDraft() {
    try {
        const saved = sessionStorage.getItem(draftKey);
        sessionStorage.removeItem(draftKey);
        return saved ? JSON.parse(saved) : null;
    } catch {
        return null;
    }
}
