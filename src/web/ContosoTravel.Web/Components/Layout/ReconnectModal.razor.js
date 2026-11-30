// The .NET 11 template's reconnect handler. A reload after a rejected or failed reconnect (a new revision or a restarted
// replica) starts a new circuit, so the typed request is saved first and Home.razor.js hands it to the new page.
const draftKey = "contoso-travel-portal-draft";

// Set up event handlers
const reconnectModal = document.getElementById("components-reconnect-modal");
reconnectModal.addEventListener("components-reconnect-state-changed", handleReconnectStateChanged);

const retryButton = document.getElementById("components-reconnect-button");
retryButton.addEventListener("click", retry);

const resumeButton = document.getElementById("components-resume-button");
resumeButton.addEventListener("click", resume);

function handleReconnectStateChanged(event) {
    if (event.detail.state === "show") {
        reconnectModal.showModal();
    } else if (event.detail.state === "hide") {
        reconnectModal.close();
    } else if (event.detail.state === "failed") {
        document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
    } else if (event.detail.state === "rejected") {
        reloadKeepingDraft();
    }
}

async function retry() {
    document.removeEventListener("visibilitychange", retryWhenDocumentBecomesVisible);

    try {
        // Reconnect will asynchronously return:
        // - true to mean success
        // - false to mean we reached the server, but it rejected the connection (e.g., unknown circuit ID)
        // - exception to mean we didn't reach the server (this can be sync or async)
        const successful = await Blazor.reconnect();
        if (!successful) {
            // We have been able to reach the server, but the circuit is no longer available.
            // We'll reload the page so the user can continue using the app as quickly as possible.
            const resumeSuccessful = await Blazor.resumeCircuit();
            if (!resumeSuccessful) {
                reloadKeepingDraft();
            } else {
                reconnectModal.close();
            }
        }
    } catch (err) {
        // We got an exception, server is currently unavailable
        document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
    }
}

async function resume() {
    try {
        const successful = await Blazor.resumeCircuit();
        if (!successful) {
            reloadKeepingDraft();
        }
    } catch {
        reconnectModal.classList.replace("components-reconnect-paused", "components-reconnect-resume-failed");
    }
}

async function retryWhenDocumentBecomesVisible() {
    if (document.visibilityState === "visible") {
        await retry();
    }
}

function reloadKeepingDraft() {
    saveDraft();
    location.reload();
}

// Reads the request from the page as the browser shows it: the server-side state of the old circuit is gone.
function saveDraft() {
    try {
        const message = document.getElementById("request-text")?.value ?? "";
        const receipts = Array.from(document.querySelectorAll("[data-receipt]"))
            .filter((receipt) => receipt.checked)
            .map((receipt) => receipt.dataset.receipt);
        if (message.trim() || receipts.length) {
            sessionStorage.setItem(draftKey, JSON.stringify({ message, receipts }));
        }
    } catch {
        // Storage can be unavailable (private mode, quota); the reload still goes ahead.
    }
}
