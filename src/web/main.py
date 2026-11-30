"""FastAPI demonstration surface for the Contoso Travel Hosted Agent."""
from __future__ import annotations

import asyncio
import json
import logging
import os
import time
from pathlib import Path
from typing import Any

from azure.ai.projects import AIProjectClient
from azure.identity import DefaultAzureCredential
from fastapi import FastAPI, Request
from fastapi.responses import HTMLResponse, JSONResponse
from fastapi.staticfiles import StaticFiles
from fastapi.templating import Jinja2Templates

try:
    from .evidence import summarize_response
except ImportError:
    from evidence import summarize_response

logger = logging.getLogger("contoso-travel-web")
HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parents[1]
FIXTURE_ROOT = Path(os.getenv("CONTOSO_FIXTURES_DIR", REPO_ROOT / "data" / "fixtures"))
PORTAL_PROMPTS_FILE = Path(
    os.getenv("CONTOSO_PORTAL_PROMPTS_FILE", REPO_ROOT / "data" / "portal-prompts.json")
)
AGENT_NAME = os.getenv("CONTOSO_AGENT_NAME", "contoso-travel")

app = FastAPI(title="Contoso Travel Concierge", version="1.0.0")
app.mount("/static", StaticFiles(directory=HERE / "static"), name="static")
app.mount("/receipts", StaticFiles(directory=FIXTURE_ROOT / "receipts"), name="receipts")
templates = Jinja2Templates(directory=HERE / "templates")

_credential = DefaultAzureCredential()
_project_client: AIProjectClient | None = None
_agent_client: Any | None = None


def _configure_monitoring() -> None:
    connection_string = os.getenv("APPLICATIONINSIGHTS_CONNECTION_STRING")
    if not connection_string:
        return
    from azure.monitor.opentelemetry import configure_azure_monitor

    configure_azure_monitor(connection_string=connection_string)


_configure_monitoring()

PORTAL_PROMPTS = json.loads(PORTAL_PROMPTS_FILE.read_text(encoding="utf-8"))
SAMPLE_PROMPTS = PORTAL_PROMPTS["prompts"]
ATTACHMENT_PREFIX = PORTAL_PROMPTS["attachment_prefix"]


def _endpoint() -> str:
    endpoint = os.getenv("FOUNDRY_PROJECT_ENDPOINT") or os.getenv(
        "AZURE_AI_PROJECT_ENDPOINT"
    )
    if not endpoint:
        raise RuntimeError(
            "Set FOUNDRY_PROJECT_ENDPOINT or AZURE_AI_PROJECT_ENDPOINT."
        )
    return endpoint


def _clients() -> tuple[AIProjectClient, Any]:
    global _project_client, _agent_client
    if _project_client is None:
        _project_client = AIProjectClient(
            endpoint=_endpoint(), credential=_credential, allow_preview=True
        )
    if _agent_client is None:
        _agent_client = _project_client.get_openai_client(agent_name=AGENT_NAME)
    return _project_client, _agent_client


def _active_agent_details() -> dict[str, Any]:
    project_client, _ = _clients()
    details = project_client.agents.get(agent_name=AGENT_NAME)
    latest_version = details.versions.latest.version
    active_version = latest_version
    endpoint = details.agent_endpoint
    if endpoint and endpoint.version_selector:
        for rule in endpoint.version_selector.version_selection_rules:
            if getattr(rule, "traffic_percentage", 0) == 100:
                selected_version = rule.agent_version
                active_version = (
                    latest_version if selected_version == "@latest" else selected_version
                )
                break
    version = project_client.agents.get_version(
        agent_name=AGENT_NAME, agent_version=active_version
    )
    metadata = dict(version.metadata or {})
    environment = dict(
        getattr(version.definition, "environment_variables", None) or {}
    )
    return {
        "agent": AGENT_NAME,
        "state": details.state,
        "active_version": active_version,
        "latest_version": latest_version,
        "version_status": version.status,
        "model": metadata.get(
            "model",
            environment.get(
                "AZURE_AI_MODEL_DEPLOYMENT_NAME",
                os.getenv("CONTOSO_MODEL_DEPLOYMENT", "unknown"),
            ),
        ),
        "configuration": metadata.get(
            "configuration",
            environment.get(
                "CONTOSO_CONFIGURATION",
                os.getenv("CONTOSO_CONFIGURATION", "baseline"),
            ),
        ),
        "instruction_sha": metadata.get(
            "instruction_sha",
            environment.get(
                "CONTOSO_INSTRUCTION_SHA",
                os.getenv("CONTOSO_INSTRUCTION_SHA", "unknown"),
            ),
        ),
    }


def _as_dict(response: Any) -> dict[str, Any]:
    if isinstance(response, dict):
        return response
    if hasattr(response, "model_dump"):
        return response.model_dump(mode="json")
    raise TypeError(f"Unsupported response type: {type(response).__name__}")


@app.get("/", response_class=HTMLResponse)
async def index(request: Request) -> HTMLResponse:
    return templates.TemplateResponse(
        request,
        "index.html",
        {"samples": SAMPLE_PROMPTS, "receipts": ["REC-001", "REC-002", "REC-003", "REC-004"]},
    )


@app.get("/api/health")
async def health() -> JSONResponse:
    try:
        runtime = await asyncio.to_thread(_active_agent_details)
        return JSONResponse({"status": "ok", **runtime})
    except Exception as error:  # health must expose a useful deployment failure
        logger.warning("Hosted Agent health lookup failed: %s", error)
        return JSONResponse(
            {"status": "degraded", "agent": AGENT_NAME, "error": str(error)},
            status_code=503,
        )


@app.post("/api/chat")
async def chat(request: Request) -> JSONResponse:
    body = await request.json()
    message = str(body.get("message", "")).strip()
    attachments = [str(value) for value in body.get("attachments", [])]
    if not message:
        return JSONResponse({"error": "message is required"}, status_code=400)
    if attachments:
        message += ATTACHMENT_PREFIX + ", ".join(attachments)

    started = time.perf_counter()
    try:
        project_client, agent_client = _clients()
        response = await asyncio.to_thread(
            agent_client.responses.create,
            input=message,
            store=False,
        )
        payload = summarize_response(_as_dict(response))
        payload["latency_ms"] = round((time.perf_counter() - started) * 1000)
        payload["runtime"] = await asyncio.to_thread(_active_agent_details)
        return JSONResponse(payload)
    except Exception as error:
        logger.exception("Hosted Agent invocation failed")
        return JSONResponse(
            {
                "error": str(error),
                "agent": AGENT_NAME,
                "latency_ms": round((time.perf_counter() - started) * 1000),
            },
            status_code=502,
        )
