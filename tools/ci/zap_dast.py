#!/usr/bin/env python3
"""DAST pasivo y determinista con OWASP ZAP.

La API efímera se ejecuta en loopback. Este proceso:

1. envía tráfico real a través del proxy de ZAP (salud, OpenAPI, Swagger y
   todas las operaciones documentadas, incluidas las autenticadas);
2. espera a que ZAP termine el análisis pasivo;
3. genera reportes HTML/JSON de ZAP y un resumen Markdown con cobertura;
4. falla si faltan rutas, reportes o si hay alertas High/Critical.

No se ejecuta Active Scan, no se usa `-I`, no se aplican exclusiones y no se
desactivan reglas pasivas. Las credenciales y los tokens son sintéticos y
efímeros; el código de confirmación se obtiene de un SMTP de captura local.
"""
from __future__ import annotations

import argparse
import base64
import email
import ipaddress
import json
import os
import re
import secrets
import string
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from dataclasses import dataclass
from datetime import datetime, timezone
from email import policy
from pathlib import Path
from typing import Any

PRIVACY_VERSION = "2026-01"
TERMS_VERSION = "2026-01"
ADMIN_STATE_FILE = Path(".ci-state/admin.json")
DAST_PHOTO_PNG = base64.b64decode(
    "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFElEQVR42mP4z8DAAMb"
    "//0MZUA4Aep8J9x7TI9wAAAAASUVORK5CYII="
)
EXPECTED_ZAP_VERSION = "2.17.0"
MIN_OPENAPI_OPERATIONS = 80
ZAP_IMAGE_REF = (
    "ghcr.io/zaproxy/zaproxy:2.17.0@sha256:"
    "9624669db72f54d86c4b46a7064518bd9bf79d8c61a4c31befa9923489f328af"
)
OUTPUT_DIR = Path("artifacts/dast-zap")
MAILBOX_DIR = Path(".dast-mail")
RISK_ORDER = ("Critical", "High", "Medium", "Low", "Informational")
RISK_BY_CODE = {"3": "High", "2": "Medium", "1": "Low", "0": "Informational"}
CONFIDENCE_BY_CODE = {
    "0": "False Positive",
    "1": "Low",
    "2": "Medium",
    "3": "High",
    "4": "Confirmed",
}
HTTP_METHODS = ("get", "post", "put", "patch", "delete", "head", "options")
AUTHENTICATED_OPERATIONS = {
    ("POST", "/api/v1/auth/logout"),
    ("DELETE", "/api/v1/cuentas/mi-cuenta"),
}
OPTIONAL_EXTERNAL_AI_OPERATIONS = {
    ("POST", "/api/v1/exploracion/busqueda-ia"),
    ("POST", "/api/v1/asistente/redaccion-espacio"),
}
VISIT_WEEKDAYS = ("Lun", "Mar", "Mié", "Jue", "Vie", "Sáb", "Dom")
VISIT_SLOTS = (
    "09:00", "10:00", "11:00", "12:00", "13:00",
    "14:00", "15:00", "16:00", "17:00", "18:00",
)
SENSITIVE_CACHE_PATHS = {
    "/api/v1/auth/registro",
    "/api/v1/auth/confirmacion-correo",
    "/api/v1/auth/confirmacion-correo/reenvio",
    "/api/v1/auth/login",
    "/api/v1/auth/refresh",
    "/api/v1/auth/logout",
    "/api/v1/cuentas/mi-cuenta",
    "/openapi/v1.json",
    "/swagger/index.html",
}
SECURITY_HEADERS = {
    "x-content-type-options": ("nosniff",),
    "x-frame-options": ("DENY", "SAMEORIGIN"),
    "referrer-policy": None,
    "permissions-policy": None,
    "content-security-policy": None,
}


class DastError(RuntimeError):
    """Error controlado que impide considerar válido el escaneo."""


@dataclass
class ResponseRecord:
    method: str
    path: str
    status: int
    headers: dict[str, str]
    auth: bool = False
    openapi: bool = True
    note: str = ""

    def as_dict(self) -> dict[str, Any]:
        return {
            "method": self.method,
            "path": self.path,
            "status": self.status,
            "auth": self.auth,
            "openapi": self.openapi,
            "note": self.note,
            "headers": self.headers,
        }


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _is_loopback_url(url: str) -> bool:
    """Indica si la URL apunta a loopback, nunca a un host productivo."""
    host = urllib.parse.urlsplit(url).hostname
    if not host:
        return False
    if host.lower() == "localhost":
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False


class HttpClient:
    """Cliente HTTP que puede enviar todo su tráfico por el proxy de ZAP."""

    def __init__(self, target: str, proxy: str | None) -> None:
        self.target = target.rstrip("/")
        self.records: list[ResponseRecord] = []
        # El runner DAST usa loopback y un proxy ZAP local. Simula el ingress
        # TLS de Azure solo dentro de loopback; nunca añade este encabezado a
        # un objetivo remoto ni a un proxy no local.
        self._forwarded_proto = (
            "https"
            if proxy and _is_loopback_url(self.target) and _is_loopback_url(proxy)
            else None
        )
        for key in ("NO_PROXY", "no_proxy"):
            os.environ.pop(key, None)

        handlers: list[Any] = [_NoRedirect()]
        if proxy:
            handlers.append(urllib.request.ProxyHandler({"http": proxy, "https": proxy}))
        else:
            handlers.append(urllib.request.ProxyHandler({}))
        self._opener = urllib.request.build_opener(*handlers)

    def request(
        self,
        method: str,
        path: str,
        *,
        body: dict[str, Any] | None = None,
        token: str | None = None,
        expected: set[int] | None = None,
        auth: bool = False,
        openapi: bool = True,
        note: str = "",
    ) -> tuple[int, bytes, dict[str, str]]:
        headers = {
            "Accept": "application/json, text/html;q=0.9, */*;q=0.1",
            "User-Agent": "UniHome-DAST/1.0",
        }
        if self._forwarded_proto:
            headers["X-Forwarded-Proto"] = self._forwarded_proto
        data = None
        if body is not None:
            data = json.dumps(body).encode("utf-8")
            headers["Content-Type"] = "application/json"
        if token:
            headers["Authorization"] = f"Bearer {token}"

        request = urllib.request.Request(
            self.target + path, data=data, headers=headers, method=method)
        try:
            with self._opener.open(request, timeout=30) as response:
                status = response.status
                payload = response.read()
                response_headers = _header_dict(response.headers)
        except urllib.error.HTTPError as error:
            status = error.code
            payload = error.read()
            response_headers = _header_dict(error.headers)
        except Exception as error:  # pragma: no cover - se valida en Actions
            raise DastError(f"No se pudo ejecutar {method} {path}: {error}") from error

        self.records.append(ResponseRecord(
            method=method,
            path=urllib.parse.urlsplit(path).path,
            status=status,
            headers=response_headers,
            auth=auth,
            openapi=openapi,
            note=note,
        ))

        if expected is not None and status not in expected:
            preview = payload[:240].decode("utf-8", errors="replace")
            raise DastError(
                f"{method} {path}: se esperaba {sorted(expected)} y se recibió "
                f"{status}. Cuerpo: {preview!r}")

        return status, payload, response_headers

    def request_multipart(
        self,
        method: str,
        path: str,
        *,
        files: list[tuple[str, str, str, bytes]],
        fields: dict[str, str] | None = None,
        token: str | None = None,
        expected: set[int] | None = None,
        note: str = "",
    ) -> tuple[int, bytes, dict[str, str]]:
        """Envía multipart/form-data real, necesario para la carga de fotos."""
        boundary = f"----UniHomeDast{uuid.uuid4().hex}"
        chunks: list[bytes] = []

        for name, value in (fields or {}).items():
            chunks.extend([
                f"--{boundary}\r\n".encode("ascii"),
                f'Content-Disposition: form-data; name="{name}"\r\n\r\n'.encode(
                    "ascii"),
                value.encode("utf-8"),
                b"\r\n",
            ])

        for field_name, filename, content_type, content in files:
            chunks.extend([
                f"--{boundary}\r\n".encode("ascii"),
                (
                    f'Content-Disposition: form-data; name="{field_name}"; '
                    f'filename="{filename}"\r\n'
                ).encode("ascii"),
                f"Content-Type: {content_type}\r\n\r\n".encode("ascii"),
                content,
                b"\r\n",
            ])

        chunks.append(f"--{boundary}--\r\n".encode("ascii"))
        data = b"".join(chunks)
        headers = {
            "Accept": "application/json",
            "User-Agent": "UniHome-DAST/1.0",
            "Content-Type": f"multipart/form-data; boundary={boundary}",
        }
        if self._forwarded_proto:
            headers["X-Forwarded-Proto"] = self._forwarded_proto
        if token:
            headers["Authorization"] = f"Bearer {token}"

        request = urllib.request.Request(
            self.target + path, data=data, headers=headers, method=method)
        try:
            with self._opener.open(request, timeout=30) as response:
                status = response.status
                payload = response.read()
                response_headers = _header_dict(response.headers)
        except urllib.error.HTTPError as error:
            status = error.code
            payload = error.read()
            response_headers = _header_dict(error.headers)
        except Exception as error:  # pragma: no cover - se valida en Actions
            raise DastError(
                f"No se pudo ejecutar {method} {path}: {error}") from error

        self.records.append(ResponseRecord(
            method=method,
            path=urllib.parse.urlsplit(path).path,
            status=status,
            headers=response_headers,
            auth=bool(token),
            openapi=True,
            note=note,
        ))

        if expected is not None and status not in expected:
            preview = payload[:240].decode("utf-8", errors="replace")
            raise DastError(
                f"{method} {path}: se esperaba {sorted(expected)} y se recibió "
                f"{status}. Cuerpo: {preview!r}")

        return status, payload, response_headers


class ZapApi:
    """Cliente mínimo de la API local de ZAP, sin dependencias externas."""

    def __init__(self, base_url: str, api_key: str) -> None:
        self._base = base_url.rstrip("/")
        self._key = api_key
        self._opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def _url(self, path: str) -> str:
        normalized = path.strip("/")
        return f"{self._base}/{normalized}/?apikey={urllib.parse.quote(self._key)}"

    def raw(self, path: str) -> str:
        try:
            with self._opener.open(self._url(path), timeout=30) as response:
                return response.read().decode("utf-8", errors="replace")
        except urllib.error.HTTPError as error:
            raise DastError(f"La API de ZAP respondió HTTP {error.code} en {path}.") from error
        except urllib.error.URLError as error:
            raise DastError(f"No fue posible contactar la API de ZAP: {error.reason}.") from error

    def json(self, path: str) -> dict[str, Any]:
        return json.loads(self.raw(path))

    def version(self) -> str:
        try:
            return str(self.json("JSON/core/view/version")["version"])
        except (KeyError, TypeError, json.JSONDecodeError) as error:
            raise DastError("ZAP no devolvió una versión válida.") from error

    def prepare_passive_scan(self) -> None:
        # Habilita todas las reglas pasivas instaladas; no se excluye ninguna.
        self.raw("JSON/pscan/action/enableAllScanners")

    def message_count(self) -> int:
        return int(self.json("JSON/core/view/numberOfMessages")["numberOfMessages"])

    def records_to_scan(self) -> int:
        return int(self.json("JSON/pscan/view/recordsToScan")["recordsToScan"])

    def wait_for_passive(
        self,
        expected_messages: int,
        timeout_seconds: int = 120,
    ) -> tuple[int, int]:
        deadline = time.time() + timeout_seconds
        messages = 0
        records = 0
        zeros = 0
        time.sleep(2)

        # ZAP procesa el historial de forma asíncrona. Se exige que haya visto
        # el tráfico esperado y que el contador pasivo permanezca en cero.
        while time.time() < deadline:
            messages = self.message_count()
            records = self.records_to_scan()
            if messages >= expected_messages and records == 0:
                zeros += 1
                if zeros >= 2:
                    return messages, records
            else:
                zeros = 0
            time.sleep(1)

        raise DastError(
            "ZAP no terminó el análisis pasivo: "
            f"mensajes={messages}, pendientes={records}, esperados={expected_messages}.")

    def write_reports(self, output: Path) -> dict[str, Any]:
        html = _unwrap_report(self.raw("OTHER/core/other/htmlreport"), "htmlreport")
        if "<html" not in html.lower():
            raise DastError("El reporte HTML de ZAP está vacío o no es HTML.")
        (output / "zap-report.html").write_text(html, encoding="utf-8")

        json_text = _unwrap_report(self.raw("OTHER/core/other/jsonreport"), "jsonreport")
        try:
            report = json.loads(json_text)
        except json.JSONDecodeError as error:
            raise DastError("El reporte JSON de ZAP no es JSON válido.") from error
        if not isinstance(report, dict):
            raise DastError("El reporte JSON de ZAP no tiene el formato esperado.")
        (output / "zap-report.json").write_text(
            json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

        # El reporte Markdown de ZAP es complementario; el resumen propio es
        # siempre obligatorio y contiene cobertura y evidencia del job.
        try:
            md = _unwrap_report(self.raw("OTHER/core/other/mdreport"), "mdreport")
            if md.strip():
                (output / "zap-report.md").write_text(md, encoding="utf-8")
        except (urllib.error.URLError, DastError):
            pass

        return report


def _header_dict(headers: Any) -> dict[str, str]:
    return {key.lower(): value for key, value in headers.items()}


def _unwrap_report(raw: str, name: str) -> str:
    """Acepta tanto el cuerpo crudo como el envoltorio JSON de la API."""
    value = raw.strip()
    if not value.startswith("{"):
        return raw
    try:
        parsed = json.loads(value)
    except json.JSONDecodeError:
        return raw
    if isinstance(parsed, dict) and isinstance(parsed.get(name), str):
        return parsed[name]
    return raw


def parse_openapi_operations(spec: dict[str, Any]) -> list[dict[str, Any]]:
    operations: list[dict[str, Any]] = []
    paths = spec.get("paths")
    if not isinstance(paths, dict) or not paths:
        raise DastError("OpenAPI no contiene rutas; no hay cobertura que verificar.")

    root_security = spec.get("security")
    for path, item in paths.items():
        if not isinstance(item, dict):
            continue
        for method in HTTP_METHODS:
            operation = item.get(method)
            if not isinstance(operation, dict):
                continue
            security = operation.get("security", item.get("security", root_security))
            operations.append({
                "method": method.upper(),
                "path": path,
                "auth": bool(security),
            })

    if not operations:
        raise DastError("OpenAPI no contiene operaciones HTTP.")
    return sorted(operations, key=lambda value: (value["path"], value["method"]))


SENSITIVE_PATH_PARAMETERS = {"token", "accesstoken", "refreshtoken"}


def _redact_sensitive_path(template: str, actual: str) -> str:
    """Evita publicar credenciales firmadas embebidas en rutas observadas."""
    template_parts = template.strip("/").split("/")
    actual_parts = actual.strip("/").split("/")
    if len(template_parts) != len(actual_parts):
        return actual

    redacted: list[str] = []
    for expected, observed in zip(template_parts, actual_parts):
        name = (
            expected[1:-1].lower()
            if expected.startswith("{") and expected.endswith("}")
            else ""
        )
        redacted.append("[REDACTED]" if name in SENSITIVE_PATH_PARAMETERS else observed)

    return "/" + "/".join(redacted)


def _path_matches(template: str, actual: str) -> bool:
    """Compara una ruta OpenAPI con placeholders contra la ruta real enviada."""
    template_parts = template.strip("/").split("/")
    actual_parts = actual.strip("/").split("/")
    if len(template_parts) != len(actual_parts):
        return False

    for expected, observed in zip(template_parts, actual_parts):
        if expected.startswith("{") and expected.endswith("}"):
            if not observed:
                return False
            continue
        if expected != observed:
            return False
    return True


def resolve_operation_path(
    method: str,
    actual_path: str,
    operations: list[dict[str, Any]],
) -> str | None:
    for operation in operations:
        if operation["method"] != method:
            continue
        if _path_matches(operation["path"], actual_path):
            return str(operation["path"])
    return None


def build_coverage(
    operations: list[dict[str, Any]],
    records: list[ResponseRecord],
) -> dict[str, Any]:
    routes: list[dict[str, Any]] = []
    missing: list[str] = []

    for operation in operations:
        key = (operation["method"], operation["path"])
        matches = [
            record for record in records
            if record.method == operation["method"]
            and _path_matches(str(operation["path"]), record.path)
        ]
        statuses = sorted({record.status for record in matches})
        visited = any(
            200 <= status < 300
            or (key in OPTIONAL_EXTERNAL_AI_OPERATIONS and status == 503)
            for status in statuses
        )
        if not visited:
            missing.append(f"{operation['method']} {operation['path']}")
        routes.append({
            "method": operation["method"],
            "path": operation["path"],
            "auth_required": bool(operation["auth"]) or key in AUTHENTICATED_OPERATIONS,
            "openapi": True,
            "visited": visited,
            "statuses": statuses,
            "observed_paths": sorted({
                _redact_sensitive_path(str(operation["path"]), record.path)
                for record in matches
            }),
            "notes": sorted({record.note for record in matches if record.note}),
        })

    extras: dict[tuple[str, str], list[ResponseRecord]] = {}
    for record in records:
        if resolve_operation_path(record.method, record.path, operations) is None:
            extras.setdefault((record.method, record.path), []).append(record)

    support_routes = []
    for (method, path), matches in sorted(extras.items()):
        support_routes.append({
            "method": method,
            "path": path,
            "openapi": False,
            "statuses": sorted({record.status for record in matches}),
            "notes": sorted({record.note for record in matches if record.note}),
        })

    return {
        "openapi_operations": len(operations),
        "openapi_visited": sum(1 for route in routes if route["visited"]),
        "routes": routes,
        "support_routes": support_routes,
        "missing": missing,
    }


def parse_zap_report(report: dict[str, Any]) -> dict[str, Any]:
    unique: dict[tuple[str, str], dict[str, Any]] = {}
    severity_counts = {level: 0 for level in RISK_ORDER}
    instance_counts = {level: 0 for level in RISK_ORDER}
    sites = report.get("site") or []
    if isinstance(sites, dict):
        sites = [sites]

    for site in sites:
        if not isinstance(site, dict):
            continue
        for alert in site.get("alerts") or []:
            if not isinstance(alert, dict):
                continue
            risk = _risk_label(alert)
            name = str(alert.get("name") or "Sin nombre")
            key = (risk, name)
            instances = alert.get("instances") or []
            if not isinstance(instances, list):
                instances = []
            item = unique.setdefault(key, {
                "risk": risk,
                "name": name,
                "confidence": _confidence_label(alert),
                "instances": 0,
                "uris": set(),
            })
            item["instances"] += len(instances)
            for instance in instances:
                if isinstance(instance, dict) and instance.get("uri"):
                    item["uris"].add(str(instance["uri"]))

    alerts = sorted(unique.values(), key=lambda value: (
        RISK_ORDER.index(value["risk"]) if value["risk"] in RISK_ORDER else 99,
        value["name"],
    ))
    for alert in alerts:
        severity_counts[alert["risk"]] += 1
        instance_counts[alert["risk"]] += alert["instances"]
        alert["uris"] = sorted(alert["uris"])

    return {
        "severity_counts": severity_counts,
        "instance_counts": instance_counts,
        "alerts": alerts,
        "unique_alerts": sum(severity_counts.values()),
        "instances": sum(instance_counts.values()),
    }


def _risk_label(alert: dict[str, Any]) -> str:
    riskdesc = str(alert.get("riskdesc") or "").split(" ", 1)[0]
    if riskdesc in RISK_ORDER:
        return riskdesc
    code = str(alert.get("riskcode") or "")
    return RISK_BY_CODE.get(code, "Informational")


def _confidence_label(alert: dict[str, Any]) -> str:
    confidence = str(alert.get("confidence") or "").strip()
    if confidence in CONFIDENCE_BY_CODE:
        return CONFIDENCE_BY_CODE[confidence]
    if confidence:
        return confidence
    riskdesc = str(alert.get("riskdesc") or "")
    match = re.search(r"\(([^)]+)\)", riskdesc)
    return match.group(1) if match else "n/d"


def extract_verification_code(message_bytes: bytes, recipient: str) -> str | None:
    message = email.message_from_bytes(message_bytes, policy=policy.default)
    recipients = " ".join(
        str(value) for field in ("To", "Cc") for value in message.get_all(field, [])
    ).lower()
    if recipient.lower() not in recipients:
        return None

    for part in message.walk():
        if part.get_content_type() == "text/plain":
            try:
                text = part.get_content()
            except Exception:  # pragma: no cover - mensajes MIME dañados
                continue
            match = re.search(r"(?<!\d)(\d{6})(?!\d)", str(text))
            if match:
                return match.group(1)

    for part in message.walk():
        if part.get_content_type() == "text/html":
            try:
                text = part.get_content()
            except Exception:  # pragma: no cover - mensajes MIME dañados
                continue
            text = re.sub(r"<[^>]+>", " ", str(text))
            match = re.search(r"(?<!\d)(\d{6})(?!\d)", text)
            if match:
                return match.group(1)
    return None


def wait_for_verification_code(
    mailbox: Path,
    recipient: str,
    timeout_seconds: int = 45,
) -> str:
    deadline = time.time() + timeout_seconds
    while time.time() < deadline:
        for path in sorted(mailbox.glob("*.eml")):
            try:
                code = extract_verification_code(path.read_bytes(), recipient)
            except OSError:
                continue
            if code:
                return code
        time.sleep(0.5)
    raise DastError(
        f"El SMTP de captura no recibió un código para {recipient} en "
        f"{timeout_seconds}s. El flujo de registro no puede continuar.")


def extract_password_reset_token(
    message_bytes: bytes,
    recipient: str,
) -> str | None:
    message = email.message_from_bytes(message_bytes, policy=policy.default)
    recipients = " ".join(
        str(value) for field in ("To", "Cc") for value in message.get_all(field, [])
    ).lower()
    if recipient.lower() not in recipients:
        return None

    for part in message.walk():
        if part.get_content_type() not in ("text/plain", "text/html"):
            continue
        try:
            text = str(part.get_content())
        except Exception:  # pragma: no cover - mensajes MIME dañados
            continue
        if part.get_content_type() == "text/html":
            text = re.sub(r"<[^>]+>", " ", text)
        match = re.search(r"[?&]token=([A-Za-z0-9._~%+-]+)", text)
        if match:
            return urllib.parse.unquote(match.group(1))
    return None


def wait_for_password_reset_token(
    mailbox: Path,
    recipient: str,
    timeout_seconds: int = 45,
) -> str:
    deadline = time.time() + timeout_seconds
    while time.time() < deadline:
        for path in sorted(mailbox.glob("*.eml")):
            try:
                token = extract_password_reset_token(path.read_bytes(), recipient)
            except OSError:
                continue
            if token:
                return token
        time.sleep(0.5)
    raise DastError(
        f"El SMTP de captura no recibió un enlace de recuperación para "
        f"{recipient} en {timeout_seconds}s.")


def load_admin_state(path: Path = ADMIN_STATE_FILE) -> dict[str, str]:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise DastError(
            "No está disponible el administrador sintético provisionado en CI."
        ) from error

    if not isinstance(value, dict):
        raise DastError("El estado del administrador sintético no es un objeto.")
    email = str(value.get("email") or "")
    password = str(value.get("password") or "")
    if not email or not password:
        raise DastError(
            "El estado del administrador sintético no contiene credenciales.")
    return {"email": email, "password": password}


def security_findings(records: list[ResponseRecord]) -> list[dict[str, str]]:
    findings: list[dict[str, str]] = []
    representative = [
        record for record in records
        if record.path in {"/health/live", "/openapi/v1.json",
                           "/api/v1/auth/registro", "/api/v1/auth/login"}
    ]
    reported: set[tuple[str, str, str]] = set()
    for record in representative:
        for header, expected in SECURITY_HEADERS.items():
            key = (header, record.method, record.path)
            if key in reported:
                continue
            reported.add(key)
            value = record.headers.get(header)
            if value is None:
                findings.append({
                    "severity": "WARN",
                    "header": header,
                    "finding": f"ausente en {record.method} {record.path}",
                })
            elif expected and value.strip().lower() not in {
                item.lower() for item in expected
            }:
                findings.append({
                    "severity": "WARN",
                    "header": header,
                    "finding": f"valor inesperado en {record.method} {record.path}: {value}",
                })

    cache_paths: set[str] = set()
    for record in records:
        if record.path not in SENSITIVE_CACHE_PATHS or record.path in cache_paths:
            continue
        cache = record.headers.get("cache-control", "")
        if "no-store" not in cache.lower():
            cache_paths.add(record.path)
            findings.append({
                "severity": "WARN",
                "header": "cache-control",
                "finding": f"sin no-store en {record.path}",
            })

    cookies = [
        (record, value) for record in records
        for value in [record.headers.get("set-cookie")] if value
    ]
    if not cookies:
        findings.append({
            "severity": "INFO",
            "header": "set-cookie",
            "finding": "no se observaron cookies; la sesión usa Bearer JWT",
        })
    else:
        for record, value in cookies:
            lower = value.lower()
            missing = [name for name in ("httponly", "secure", "samesite") if name not in lower]
            findings.append({
                "severity": "WARN" if missing else "INFO",
                "header": "set-cookie",
                "finding": f"{record.path}: faltan atributos {', '.join(missing)}" if missing
                else f"{record.path}: atributos de cookie presentes",
            })

    server = next((record.headers.get("server") for record in records if record.headers.get("server")), None)
    if server:
        severity = "WARN" if re.search(r"\d", server) else "INFO"
        findings.append({
            "severity": severity,
            "header": "server",
            "finding": server,
        })
    powered_by = next((record.headers.get("x-powered-by") for record in records
                       if record.headers.get("x-powered-by")), None)
    if powered_by:
        findings.append({
            "severity": "WARN",
            "header": "x-powered-by",
            "finding": powered_by,
        })

    return findings


def classify_status(
    technical_errors: list[str],
    missing_routes: list[str],
    severity_counts: dict[str, int],
    warning_findings: int = 0,
) -> str:
    if technical_errors or missing_routes:
        return "ERROR"
    if severity_counts.get("Critical", 0) or severity_counts.get("High", 0):
        return "FAIL"
    if severity_counts.get("Medium", 0) or warning_findings:
        return "WARN"
    return "PASS"


def render_markdown(
    *,
    status: str,
    target: str,
    zap_version: str,
    zap_image: str,
    generated_at: str,
    health: dict[str, Any],
    coverage: dict[str, Any],
    scan: dict[str, Any],
    headers: list[dict[str, str]],
    technical_errors: list[str],
) -> str:
    lines = [
        "# UniHome DAST — OWASP ZAP Baseline pasivo",
        "",
        f"- **Estado:** **{status}**",
        f"- **Fecha UTC:** {generated_at}",
        f"- **Objetivo:** `{target}`",
        f"- **ZAP:** `{zap_version}`",
        f"- **Imagen fijada:** `{zap_image}`",
        "- **Modo:** Baseline pasivo; no se ejecuta Active Scan ni Full Scan.",
        "- **Controles:** sin `-I`, sin `continue-on-error`, sin listas de exclusión "
        "y sin desactivar reglas pasivas.",
        "- **Criterio:** High/Critical bloquean; Medium produce WARN; un fallo "
        "técnico o una ruta no visitada produce ERROR.",
        "",
        "## Arranque y salud de la API",
        "",
    ]
    for name, item in health.items():
        lines.append(
            f"- `/{name}`: HTTP {item.get('status_code')} / estado "
            f"`{item.get('status')}`")
    lines += [
        "",
        "## Cobertura de rutas OpenAPI",
        "",
        f"- Operaciones documentadas: **{coverage.get('openapi_operations', 0)}**.",
        f"- Operaciones visitadas realmente: **{coverage.get('openapi_visited', 0)}**.",
        f"- Rutas faltantes: **{len(coverage.get('missing', []))}**.",
        "",
        "| Método | Ruta | Auth | OpenAPI | Respuestas | Visitada |",
        "|---|---|---|---|---|---|",
    ]
    for route in coverage.get("routes", []):
        statuses = ", ".join(str(value) for value in route.get("statuses", [])) or "—"
        lines.append(
            f"| {route['method']} | `{route['path']}` | "
            f"{'sí' if route.get('auth_required') else 'no'} | sí | "
            f"{statuses} | {'sí' if route.get('visited') else '**NO**'} |")
    for route in coverage.get("support_routes", []):
        statuses = ", ".join(str(value) for value in route.get("statuses", [])) or "—"
        lines.append(
            f"| {route['method']} | `{route['path']}` | no | no | "
            f"{statuses} | sí (soporte) |")
    if coverage.get("missing"):
        lines += ["", "Rutas no visitadas: " + ", ".join(
            f"`{value}`" for value in coverage["missing"])]

    lines += [
        "",
        "## Alertas ZAP por severidad",
        "",
        "| Severidad | Alertas únicas | Instancias |",
        "|---|---:|---:|",
    ]
    for risk in RISK_ORDER:
        lines.append(
            f"| {risk} | {scan['severity_counts'].get(risk, 0)} | "
            f"{scan['instance_counts'].get(risk, 0)} |")
    if scan.get("alerts"):
        lines += [
            "",
            "| Severidad | Regla | Confianza | Instancias |",
            "|---|---|---|---:|",
        ]
        for alert in scan["alerts"]:
            lines.append(
                f"| {alert['risk']} | {alert['name']} | {alert['confidence']} | "
                f"{alert['instances']} |")
    else:
        lines += ["", "No se reportaron alertas ZAP."]

    lines += [
        "",
        "## Hallazgos de cabeceras y sesión",
        "",
        "| Severidad | Cabecera | Hallazgo |",
        "|---|---|---|",
    ]
    if headers:
        for finding in headers:
            lines.append(
                f"| {finding['severity']} | `{finding['header']}` | "
                f"{finding['finding']} |")
    else:
        lines.append("| INFO | — | Sin hallazgos adicionales |")

    lines += [
        "",
        "## Alcance y evidencia",
        "",
        "- La API se ejecutó en loopback con MongoDB efímero y un SMTP de "
        "captura local; no se usaron Atlas, Brevo, Azure ni secretos reales.",
        "- Las cuentas se crearon y confirmaron mediante los endpoints reales de "
        "la API. Los tokens no se guardaron en los artefactos.",
        "- El runner usa HTTP de loopback, pero el cliente DAST añade "
        "`X-Forwarded-Proto: https` solo si objetivo y proxy son loopback; la "
        "API confía en esa cabecera únicamente desde Proxy__KnownProxies. "
        "Así se simula el ingress TLS sin abrir puertos ni confiar en clientes "
        "remotos; un HTTP directo no obtiene sesión documental.",
        "- Fuera de alcance: Active Scan, Full Scan, pruebas de carga, datos "
        "reales, Atlas, Brevo y Azure.",
        "- Reportes: `zap-report.html`, `zap-report.json`, "
        "`dast-report.md`, `route-coverage.json` y `security-headers.json`.",
    ]
    if technical_errors:
        lines += ["", "## Errores técnicos", ""]
        lines += [f"- {error}" for error in technical_errors]
    lines.append("")
    return "\n".join(lines)


def _write_json(path: Path, value: Any) -> None:
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")


def _generate_password() -> str:
    alphabet = string.ascii_letters + string.digits
    suffix = "".join(secrets.choice(alphabet) for _ in range(24))
    return f"Dast{suffix}1"


def _register_payload(email: str, password: str) -> dict[str, Any]:
    return {
        "nombreCompleto": "Cuenta DAST",
        "correo": email,
        "fechaNacimiento": "2004-05-10",
        "genero": "Mujer",
        "contrasena": password,
        "confirmarContrasena": password,
        "aceptoAvisoPrivacidad": True,
        "versionAvisoPrivacidad": PRIVACY_VERSION,
    }


def _json_body(payload: bytes) -> dict[str, Any]:
    try:
        value = json.loads(payload)
    except json.JSONDecodeError as error:
        raise DastError("La API devolvió un cuerpo que no es JSON.") from error
    if not isinstance(value, dict):
        raise DastError("La API devolvió un JSON con formato inesperado.")
    return value


def _login(
    http: HttpClient,
    email: str,
    password: str,
    note: str,
) -> tuple[str, str]:
    _, payload, _ = http.request(
        "POST", "/api/v1/auth/login",
        body={"correo": email, "contrasena": password},
        expected={200}, note=note)
    tokens = _json_body(payload)
    access = str(tokens.get("accessToken") or "")
    refresh = str(tokens.get("refreshToken") or "")
    if not access:
        raise DastError(f"{note} no devolvió accessToken.")
    return access, refresh


def _register_account(
    http: HttpClient,
    mailbox: Path,
    password: str,
    role: str,
) -> str:
    account_email = f"dast.{role}.{uuid.uuid4().hex}@uni.edu"
    _, payload, _ = http.request(
        "POST", "/api/v1/auth/registro",
        body=_register_payload(account_email, password),
        expected={201}, note=f"registro {role}")
    response = _json_body(payload)
    if response.get("correoConfirmacionEnviado") is not True:
        raise DastError(
            f"El registro {role} no confirmó el envío por SMTP; "
            "el doble de captura no está operativo.")
    code = wait_for_verification_code(mailbox, account_email)
    http.request(
        "POST", "/api/v1/auth/confirmacion-correo",
        body={"correo": account_email, "codigo": code},
        expected={200}, note=f"confirmación {role}")
    return account_email


def _response_id(payload: bytes, operation: str) -> str:
    value = _json_body(payload)
    identifier = str(value.get("id") or "")
    if not identifier:
        raise DastError(f"{operation} no devolvió id.")
    return identifier


def _publish_unit_for_exploration(unit_id: str) -> None:
    """Publica el fixture M04/M07 directamente en la base efímera.

    Lo usa RESTler para que las rutas públicas tengan datos; el job DAST ya no
    lo necesita porque aprueba el expediente con el endpoint real de Sprint 5.
    La base es exclusiva y desechable, y el fixture solo se marca
    Aprobada/Disponible para poder ejercer los endpoints públicos y autenticados
    con respuestas 2xx. No se ejecuta en producción.
    """
    container = os.environ.get("MONGO_CONTAINER_ID", "").strip()
    database = os.environ.get("MONGO_DAST_DATABASE", "").strip()

    if not container or not database:
        raise DastError(
            "Faltan MONGO_CONTAINER_ID/MONGO_DAST_DATABASE para publicar el fixture M04.")

    try:
        normalized = uuid.UUID(unit_id).hex
    except ValueError as error:
        raise DastError("El alta de unidad devolvió un id no válido.") from error

    script = (
        f'const database = db.getSiblingDB({json.dumps(database)});'
        f'const result = database.unidades.updateOne('
        f'{{_id: {json.dumps(normalized)}}},'
        f'{{$set: {{estadoPublicacion: "Aprobada", estadoOcupacion: "Disponible"}}}});'
        'if (result.matchedCount !== 1) {'
        '  throw new Error("fixture M04 no encontrado");'
        '}'
    )
    completed = subprocess.run(
        ["docker", "exec", container, "mongosh", "--quiet", "--eval", script],
        capture_output=True,
        text=True,
        check=False,
    )

    if completed.returncode != 0:
        raise DastError("No se pudo publicar el fixture M04 en MongoDB efímero.")


def run_scan(args: argparse.Namespace) -> int:
    target = args.target.rstrip("/")
    output = Path(OUTPUT_DIR)
    output.mkdir(parents=True, exist_ok=True)
    mailbox = Path(MAILBOX_DIR)
    generated_at = datetime.now(timezone.utc).isoformat()
    password = _generate_password()
    recovery_password = _generate_password()
    technical_errors: list[str] = []
    health: dict[str, Any] = {}

    admin = load_admin_state()
    http = HttpClient(target, args.proxy)
    zap = ZapApi(args.zap_api, args.zap_api_key)

    # La documentación interna ya no es anónima. Se comprueba primero el
    # rechazo sin sesión y luego se descarga el contrato con el administrador
    # sintético provisionado por el job; nunca se usa un token productivo.

    access_admin, _ = _login(
        http, admin["email"], admin["password"], "login administrador")

    version = zap.version()
    if version != EXPECTED_ZAP_VERSION:
        technical_errors.append(
            f"Versión ZAP inesperada: {version}; se esperaba {EXPECTED_ZAP_VERSION}.")
    zap.prepare_passive_scan()

    for name in ("health/live", "health/ready"):
        status, payload, _ = http.request(
            "GET", f"/{name}", expected={200}, openapi=False, note="salud")
        body = _json_body(payload)
        health[name.replace("/", "-")] = {
            "status_code": status,
            "status": body.get("status"),
        }
        if body.get("status") != "Healthy":
            raise DastError(f"/{name} no reportó Healthy: {body.get('status')!r}")
    _write_json(output / "api-health.json", health)

    http.request(
        "GET", "/openapi/v1.json", expected={401}, openapi=False,
        note="OpenAPI sin sesión")
    http.request(
        "GET", "/swagger/index.html", expected={302}, openapi=False,
        note="Swagger UI sin sesión redirige a login")
    http.request(
        "GET", "/swagger/login", expected={200}, openapi=False,
        note="Login documental público")

    _, spec_payload, _ = http.request(
        "GET", "/openapi/v1.json", expected={200}, token=access_admin,
        auth=True, openapi=False, note="OpenAPI administrador")
    spec = _json_body(spec_payload)
    operations = parse_openapi_operations(spec)
    if len(operations) < MIN_OPENAPI_OPERATIONS:
        technical_errors.append(
            f"OpenAPI expone {len(operations)} operaciones; se exigen al menos "
            f"{MIN_OPENAPI_OPERATIONS} para no reducir la cobertura DAST.")
    _write_json(output / "openapi-operations.json", operations)

    http.request(
        "GET", "/swagger/index.html", expected={200}, token=access_admin,
        auth=True, openapi=False, note="Swagger UI administrador")
    http.request(
        "GET", "/", expected={302}, token=access_admin, auth=True,
        openapi=False, note="redirección raíz")

    # M01: cuentas A (operaciones normales), C (borrado) y R (recuperación).
    account_a = _register_account(http, mailbox, password, "a")
    access_a, refresh_a = _login(http, account_a, password, "login A")

    account_c = _register_account(http, mailbox, password, "c")
    access_c, _ = _login(http, account_c, password, "login C")

    account_r = _register_account(http, mailbox, recovery_password, "r")

    # M13 (HU-072/073/074): el administrador busca la cuenta D por correo,
    # la suspende y la reactiva, y edita su nombre y correo.
    account_d = _register_account(http, mailbox, password, "d")
    _, admin_search_payload, _ = http.request(
        "GET", f"/api/v1/admin/cuentas?buscar={urllib.parse.quote(account_d)}",
        token=access_admin, expected={200}, auth=True, note="buscar cuenta D admin")
    admin_search = json.loads(admin_search_payload)
    if not isinstance(admin_search, list) or not admin_search:
        raise DastError("La búsqueda administrativa no encontró la cuenta D.")
    account_d_id = str(admin_search[0].get("id") or "")
    if not account_d_id:
        raise DastError("La búsqueda administrativa no devolvió el id de la cuenta D.")
    http.request(
        "PUT", f"/api/v1/admin/cuentas/{account_d_id}/estado",
        body={"suspendida": True},
        token=access_admin, expected={200}, auth=True, note="suspender cuenta D")
    http.request(
        "PUT", f"/api/v1/admin/cuentas/{account_d_id}/estado",
        body={"suspendida": False},
        token=access_admin, expected={200}, auth=True, note="reactivar cuenta D")
    account_d_edited = f"dast.d.editada.{uuid.uuid4().hex}@uni.edu"
    http.request(
        "PUT", f"/api/v1/admin/cuentas/{account_d_id}",
        body={"nombreCompleto": "Cuenta D Editada", "correo": account_d_edited},
        token=access_admin, expected={200}, auth=True, note="editar cuenta D")

    http.request(
        "POST", "/api/v1/auth/confirmacion-correo/reenvio",
        body={"correo": account_a}, expected={202}, note="reenvío A")
    _, refresh_payload, _ = http.request(
        "POST", "/api/v1/auth/refresh",
        body={"refreshToken": refresh_a}, expected={200}, note="refresh A")
    refreshed = _json_body(refresh_payload)
    access_refreshed = str(refreshed.get("accessToken") or "")
    refresh_refreshed = str(refreshed.get("refreshToken") or "")
    if not access_refreshed or not refresh_refreshed:
        raise DastError("El refresh A no devolvió accessToken y refreshToken.")

    http.request(
        "POST", "/api/v1/auth/logout", token=access_refreshed,
        expected={204}, auth=True, note="logout A")
    http.request(
        "POST", "/api/v1/auth/refresh",
        body={"refreshToken": refresh_refreshed},
        expected={401}, note="refresh tras logout")
    http.request(
        "DELETE", "/api/v1/cuentas/mi-cuenta",
        body={"contrasena": password, "confirmacionPerdidaInformacion": True},
        token=access_c, expected={204}, auth=True, note="borrado C")
    http.request(
        "POST", "/api/v1/auth/login",
        body={"correo": account_c, "contrasena": password},
        expected={401, 403}, note="login C tras borrado")

    # La cuenta A sigue activa: se vuelve a iniciar sesión para M02/M05.
    access_a, _ = _login(http, account_a, password, "login A posterior")

    # M02: perfil autenticado y edición parcial del propio perfil (HU-091).
    http.request(
        "GET", "/api/v1/perfil/mi-perfil", token=access_a,
        expected={200}, auth=True, note="perfil A")
    _, profile_payload, _ = http.request(
        "PATCH", "/api/v1/perfil/mi-perfil",
        body={"nombreCompleto": "Cuenta DAST A"},
        token=access_a, expected={200}, auth=True, note="edición perfil A")
    if _json_body(profile_payload).get("nombreCompleto") != "Cuenta DAST A":
        raise DastError("La edición del perfil A no persistió el nombre completo.")

    # M03: catálogo público y administración sintética.
    http.request(
        "GET", "/api/v1/universidades?buscar=DAST", expected={200},
        note="búsqueda universidades")
    university_name = f"DAST Universidad {uuid.uuid4().hex}"
    _, university_payload, _ = http.request(
        "POST", "/api/v1/admin/universidades",
        body={"nombreYCampus": university_name},
        token=access_admin, expected={201}, auth=True,
        note="alta universidad admin")
    university_id = _response_id(university_payload, "alta universidad")
    http.request(
        "GET", "/api/v1/admin/universidades?page=1&pageSize=50",
        token=access_admin, expected={200}, auth=True,
        note="listado universidades admin")
    http.request(
        "PUT", f"/api/v1/admin/universidades/{university_id}",
        body={"nombreYCampus": f"{university_name} Editada"},
        token=access_admin, expected={200}, auth=True,
        note="edición universidad admin")
    http.request(
        "PUT", f"/api/v1/admin/universidades/{university_id}/estado",
        body={"activa": False},
        token=access_admin, expected={200}, auth=True,
        note="desactivación universidad admin")
    http.request(
        "PUT", f"/api/v1/admin/universidades/{university_id}/estado",
        body={"activa": True},
        token=access_admin, expected={200}, auth=True,
        note="reactivación universidad admin")

    # M02/M03 (HU-087): A fija su universidad actual desde el perfil.
    http.request(
        "PUT", "/api/v1/perfil/mi-universidad",
        body={"universidadId": university_id},
        token=access_a, expected={200}, auth=True, note="cambiar universidad A")

    # M05: propiedad, unidad, servicios, zona, fotos y vista previa.
    _, property_payload, _ = http.request(
        "POST", "/api/v1/propiedades",
        body={
            "nombre": f"DAST Propiedad {uuid.uuid4().hex}",
            "direccion": "Calle DAST 123",
            "colonia": "Centro",
            "tipoPropiedad": "Casa",
            "universidadId": university_id,
            "latitud": 19.4326,
            "longitud": -99.1332,
        },
        token=access_a, expected={201}, auth=True, note="alta propiedad")
    property_id = _response_id(property_payload, "alta propiedad")

    _, unit_payload, _ = http.request(
        "POST", f"/api/v1/propiedades/{property_id}/unidades",
        body={
            "tipoUnidad": "Habitacion",
            "ocupacion": "Individual",
            "lugares": 1,
            "precioMensualPorLugarMxn": 3500,
            "tamanoM2": 15,
            "paraQuien": "Mixto",
            "bano": "Privado",
            "mobiliario": "Amueblado",
            "muebles": ["Cama", "Escritorio"],
            "plantillaBase": "HabitacionIndividual",
        },
        token=access_a, expected={201}, auth=True, note="alta unidad")
    unit_id = _response_id(unit_payload, "alta unidad")

    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/servicios",
        body={"servicios": [{
            "nombre": "Internet",
            "modalidad": "Incluido",
            "montoMensualMxn": 500,
        }]},
        token=access_a, expected={200}, auth=True, note="servicios unidad")
    http.request(
        "POST", "/api/v1/asistente/redaccion-espacio",
        body={
            "tipoPropiedad": "Casa",
            "colonia": "Zona DAST",
            "universidadId": university_id,
            "notasZona": "A dos cuadras del transporte público.",
            "notasReglas": "Respetar horario de descanso nocturno.",
        },
        token=access_a, expected={200, 503}, auth=True,
        note="asistente redacción IA")
    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/zona-reglas",
        body={
            "informacionZona": "Zona DAST",
            "reglasConvivencia": "Reglas DAST",
        },
        token=access_a, expected={200}, auth=True, note="zona y reglas unidad")

    http.request_multipart(
        "POST", f"/api/v1/unidades/{unit_id}/fotos",
        files=[("Fotos", "foto.png", "image/png", DAST_PHOTO_PNG)],
        token=access_a, expected={200}, note="carga foto unidad")

    _, preview_payload, _ = http.request(
        "GET", f"/api/v1/unidades/{unit_id}/vista-previa",
        token=access_a, expected={200}, auth=True, note="vista previa unidad")
    preview = _json_body(preview_payload)
    photo_url = str(preview.get("fotoPrincipalUrl") or "")
    photo_path = urllib.parse.urlsplit(photo_url).path
    if not photo_path.startswith("/api/v1/fotos/"):
        raise DastError("La vista previa no devolvió una ruta de foto válida.")
    http.request(
        "GET", photo_path, token=access_a,
        expected={200}, auth=True, note="lectura foto")

    # M05 (HU-035): detalle completo de la unidad propia.
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/detalle",
        token=access_a, expected={200}, auth=True, note="detalle unidad")

    # Sprint 6 / HU-033: "Mis propiedades" agrupa la propiedad y su habitación.
    _, my_properties_payload, _ = http.request(
        "GET", "/api/v1/mis-propiedades",
        token=access_a, expected={200}, auth=True, note="mis propiedades")
    try:
        my_properties = json.loads(my_properties_payload)
    except json.JSONDecodeError as error:
        raise DastError("Mis propiedades no devolvió un cuerpo JSON.") from error
    if not isinstance(my_properties, list) or not my_properties:
        raise DastError("Mis propiedades no devolvió ninguna propiedad.")

    http.request(
        "POST", "/api/v1/publicaciones/primera/terminos",
        body={"versionTerminos": TERMS_VERSION},
        token=access_a, expected={200}, auth=True, note="aceptación términos")

    # M06: documentos reales, estado propio, mapa privado y lectura administrativa.
    _, ine_payload, _ = http.request_multipart(
        "POST", "/api/v1/expedientes/mi-expediente/ine",
        files=[("Archivo", "ine.png", "image/png", DAST_PHOTO_PNG)],
        token=access_a, expected={200}, note="carga INE")
    expediente_id = _response_id(ine_payload, "carga INE")
    http.request_multipart(
        "POST", "/api/v1/expedientes/mi-expediente/comprobante",
        files=[("Archivo", "predial.png", "image/png", DAST_PHOTO_PNG)],
        token=access_a, expected={200}, note="carga comprobante")
    http.request(
        "POST", "/api/v1/publicaciones/primera/enviar",
        token=access_a, expected={200}, auth=True,
        note="envío primera publicación")

    _, own_payload, _ = http.request(
        "GET", "/api/v1/expedientes/mi-expediente",
        token=access_a, expected={200}, auth=True, note="estado propio A")
    own = _json_body(own_payload)
    if own.get("estado") != "EnRevision":
        raise DastError("El expediente A no está EnRevision tras el envío.")
    _, map_payload, _ = http.request(
        "GET", "/api/v1/mi-publicacion/estado-mapa",
        token=access_a, expected={200}, auth=True, note="mapa privado A")
    map_data = _json_body(map_payload)
    if not str(map_data.get("id") or ""):
        raise DastError("El mapa privado A no devolvió una unidad.")
    if map_data.get("etiqueta") != "Tu espacio · En revisión":
        raise DastError("El mapa privado A no devolvió la etiqueta esperada.")

    http.request(
        "GET", "/api/v1/admin/expedientes",
        token=access_admin, expected={200}, auth=True,
        note="bandeja expedientes admin")
    http.request(
        "GET", f"/api/v1/admin/expedientes/{expediente_id}",
        token=access_admin, expected={200}, auth=True,
        note="detalle expediente admin")
    _, document_url_payload, _ = http.request(
        "GET", f"/api/v1/admin/expedientes/{expediente_id}/documentos/ine",
        token=access_admin, expected={200}, auth=True,
        note="enlace documento admin")
    document_data = _json_body(document_url_payload)
    document_url = str(document_data.get("url") or "")
    document_path = urllib.parse.urlsplit(document_url).path
    if not document_path.startswith("/api/v1/expedientes/documentos/"):
        raise DastError("El detalle no devolvió un enlace documental válido.")
    http.request(
        "GET", document_path, token=access_admin, expected={200}, auth=True,
        note="lectura documento admin")

    # HU-024: aprobación humana real. La unidad debe aparecer en M04 después.
    http.request(
        "POST", f"/api/v1/admin/expedientes/{expediente_id}/aprobar",
        token=access_admin, expected={200}, auth=True,
        note="aprobación expediente admin")

    # M15: el arrendador A define su horario de visitas antes de que B
    # solicite una. Todos los días y turnos garantizan disponibilidad futura
    # incluso si el job corre cerca de la medianoche de Ciudad de México.
    http.request(
        "GET", "/api/v1/mis-horarios-visita", token=access_a,
        expected={200}, auth=True, note="consulta horario visitas A")
    http.request(
        "PUT", "/api/v1/mis-horarios-visita",
        body={"days": list(VISIT_WEEKDAYS), "slots": list(VISIT_SLOTS)},
        token=access_a, expected={200}, auth=True,
        note="reemplazo horario visitas A")

    # HU-025: rechazo humano real con motivo obligatorio en una segunda cuenta.
    account_b = _register_account(http, mailbox, password, "b")
    access_b, _ = _login(http, account_b, password, "login B")
    http.request(
        "GET", "/api/v1/perfil/mi-perfil", token=access_b,
        expected={200}, auth=True, note="perfil B")

    # M15: B consulta la disponibilidad real de la unidad publicada de A,
    # solicita el último día disponible (siempre futuro, dentro de 14 días),
    # lista sus visitas y A confirma la solicitud.
    _, availability_payload, _ = http.request(
        "GET", f"/api/v1/unidades/{unit_id}/horarios-visita",
        token=access_b, expected={200}, auth=True,
        note="horarios de visita unidad A")
    availability = _json_body(availability_payload)
    available_days = availability.get("days")
    if not isinstance(available_days, list) or not available_days:
        raise DastError("La unidad publicada de A no devolvió días de visita disponibles.")
    last_day = available_days[-1]
    visit_date = str(last_day.get("fechaIso") or "")
    visit_slots = last_day.get("slots")
    if not visit_date or not isinstance(visit_slots, list) or not visit_slots:
        raise DastError("El último día de visitas no incluyó fecha y turnos válidos.")
    visit_time = str(visit_slots[0])
    _, visit_payload, _ = http.request(
        "POST", f"/api/v1/unidades/{unit_id}/visitas",
        body={
            "fechaIso": visit_date,
            "time": visit_time,
            "note": "Visita DAST al espacio publicado",
        },
        token=access_b, expected={201}, auth=True,
        note="solicitar visita unidad A")
    visit_request_id = str(_json_body(visit_payload).get("requestId") or "")
    if not visit_request_id:
        raise DastError("La solicitud de visita de B no devolvió requestId.")
    http.request(
        "GET", "/api/v1/visitas?rol=estudiante&limite=50",
        token=access_b, expected={200}, auth=True,
        note="visitas como estudiante B")
    http.request(
        "GET", "/api/v1/visitas?rol=arrendador&limite=50",
        token=access_a, expected={200}, auth=True,
        note="visitas como arrendador A")
    http.request(
        "PATCH", f"/api/v1/visitas/{visit_request_id}/estado",
        body={"status": "Confirmada"},
        token=access_a, expected={200}, auth=True,
        note="confirmar visita A")
    _, property_b_payload, _ = http.request(
        "POST", "/api/v1/propiedades",
        body={
            "nombre": f"DAST Propiedad B {uuid.uuid4().hex}",
            "direccion": "Calle DAST 456",
            "colonia": "Centro",
            "tipoPropiedad": "Casa",
            "universidadId": university_id,
            "latitud": 19.4327,
            "longitud": -99.1333,
        },
        token=access_b, expected={201}, auth=True, note="alta propiedad B")
    property_b_id = _response_id(property_b_payload, "alta propiedad B")
    _, unit_b_payload, _ = http.request(
        "POST", f"/api/v1/propiedades/{property_b_id}/unidades",
        body={
            "tipoUnidad": "Habitacion",
            "ocupacion": "Individual",
            "lugares": 1,
            "precioMensualPorLugarMxn": 3600,
            "tamanoM2": 16,
            "paraQuien": "Mixto",
            "bano": "Privado",
            "mobiliario": "Amueblado",
            "muebles": ["Cama", "Escritorio"],
            "plantillaBase": "HabitacionIndividual",
        },
        token=access_b, expected={201}, auth=True, note="alta unidad B")
    unit_b_id = _response_id(unit_b_payload, "alta unidad B")
    http.request_multipart(
        "POST", f"/api/v1/unidades/{unit_b_id}/fotos",
        files=[("Fotos", "foto-b.png", "image/png", DAST_PHOTO_PNG)],
        token=access_b, expected={200}, note="carga foto unidad B")
    http.request(
        "POST", "/api/v1/publicaciones/primera/terminos",
        body={"versionTerminos": TERMS_VERSION},
        token=access_b, expected={200}, auth=True, note="aceptación términos B")
    _, ine_b_payload, _ = http.request_multipart(
        "POST", "/api/v1/expedientes/mi-expediente/ine",
        files=[("Archivo", "ine-b.png", "image/png", DAST_PHOTO_PNG)],
        token=access_b, expected={200}, note="carga INE B")
    expediente_b_id = _response_id(ine_b_payload, "carga INE B")
    http.request_multipart(
        "POST", "/api/v1/expedientes/mi-expediente/comprobante",
        files=[("Archivo", "predial-b.png", "image/png", DAST_PHOTO_PNG)],
        token=access_b, expected={200}, note="carga comprobante B")
    http.request(
        "POST", "/api/v1/publicaciones/primera/enviar",
        token=access_b, expected={200}, auth=True,
        note="envío primera publicación B")
    _, own_b_payload, _ = http.request(
        "GET", "/api/v1/expedientes/mi-expediente",
        token=access_b, expected={200}, auth=True, note="estado propio B")
    own_b = _json_body(own_b_payload)
    if own_b.get("estado") != "EnRevision":
        raise DastError("El expediente B no está EnRevision tras el envío.")
    _, map_b_payload, _ = http.request(
        "GET", "/api/v1/mi-publicacion/estado-mapa",
        token=access_b, expected={200}, auth=True, note="mapa privado B")
    map_b = _json_body(map_b_payload)
    if not str(map_b.get("id") or ""):
        raise DastError("El mapa privado B no devolvió una unidad.")
    rejection_reason = "Documento ilegible en la revisión DAST"
    http.request(
        "POST", f"/api/v1/admin/expedientes/{expediente_b_id}/rechazar",
        body={"motivo": rejection_reason},
        token=access_admin, expected={200}, auth=True,
        note="rechazo expediente admin")
    _, rejected_payload, _ = http.request(
        "GET", "/api/v1/expedientes/mi-expediente",
        token=access_b, expected={200}, auth=True,
        note="estado propio B tras rechazo")
    rejected = _json_body(rejected_payload)
    if rejected.get("estado") != "Rechazado":
        raise DastError("El expediente B no quedó Rechazado tras la decisión.")
    decision = rejected.get("decision") or {}
    if decision.get("motivo") != rejection_reason:
        raise DastError("El motivo de rechazo no se expone al solicitante B.")

    # M04/M07: la aprobación real de A publica la unidad; se visitan las rutas
    # públicas y autenticadas de exploración y favoritos con datos reales.
    http.request(
        "GET", f"/api/v1/exploracion/mapa?universidadId={university_id}",
        expected={200}, note="exploración mapa")
    http.request(
        "GET",
        f"/api/v1/exploracion/lista?universidadId={university_id}"
        "&precioMaxMxn=4500&soloIndividual=true&paraQuien=Mixto",
        expected={200}, note="exploración lista y filtros")
    http.request(
        "POST", "/api/v1/exploracion/busqueda-ia",
        body={"consulta": "cuarto individual cerca de universidad menos de 4500"},
        expected={200, 503}, note="exploración búsqueda IA")
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/tarjeta",
        expected={200}, note="tarjeta pública")
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/ficha",
        token=access_a, expected={200}, auth=True, note="ficha autenticada")
    http.request(
        "PUT", f"/api/v1/favoritos/{unit_id}",
        token=access_a, expected={204}, auth=True, note="alta favorito")
    http.request(
        "GET", "/api/v1/favoritos",
        token=access_a, expected={200}, auth=True, note="lista favoritos")
    http.request(
        "DELETE", f"/api/v1/favoritos/{unit_id}",
        token=access_a, expected={204}, auth=True, note="baja favorito")

    # M14: registro y baja del token push del teléfono. Con Push:Enabled=false
    # (appsettings.Development.json) el DAST nunca llama a la Expo Push API.
    push_token = f"ExponentPushToken[dast{uuid.uuid4().hex}]"
    http.request(
        "POST", "/api/v1/dispositivos/push-token",
        body={"token": push_token, "plataforma": "android"},
        token=access_a, expected={204}, auth=True, note="registro token push")
    http.request(
        "DELETE", "/api/v1/dispositivos/push-token",
        body={"token": push_token},
        token=access_a, expected={204}, auth=True, note="baja token push")

    # M09: invitación, vínculo con código, mantenimiento y baja/abandono.
    # B se une a la unidad aprobada de A como inquilino.
    _, invitation_payload, _ = http.request(
        "GET", f"/api/v1/unidades/{unit_id}/invitacion",
        token=access_a, expected={200}, auth=True, note="invitación unidad A")
    invitation_code = str(_json_body(invitation_payload).get("codigo") or "")
    if not invitation_code:
        raise DastError("La invitación de la unidad A no devolvió un código.")
    http.request(
        "POST", "/api/v1/unidades/unirse",
        body={"codigo": invitation_code},
        token=access_b, expected={200}, auth=True, note="unirse con código B")

    # M10: configuración y división de renta del periodo vigente (HU-050/051/052/053/054).
    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/renta/2026-11",
        body={
            "rentaTotalMxn": 6000,
            "diaCorte": 5,
            "conceptos": [
                {"nombre": "Renta", "esFijo": True},
                {"nombre": "Mantenimiento", "esFijo": True},
                {"nombre": "Luz", "esFijo": False},
                {"nombre": "Gas", "esFijo": False},
            ],
        },
        token=access_a, expected={200}, auth=True, note="configurar renta unidad A")
    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/renta/2026-11/division",
        body={"metodo": "Igual"},
        token=access_a, expected={200}, auth=True, note="dividir renta en partes iguales")

    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/mantenimiento",
        body={"enMantenimiento": True},
        token=access_a, expected={200}, auth=True, note="activar mantenimiento")
    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/mantenimiento",
        body={"enMantenimiento": False},
        token=access_a, expected={200}, auth=True, note="desactivar mantenimiento")
    # HU-094: el propietario obtiene el accountId del inquilino desde el
    # endpoint real, igual que lo haría Android; nunca se decodifica el token.
    _, tenants_payload, _ = http.request(
        "GET", f"/api/v1/unidades/{unit_id}/inquilinos",
        token=access_a, expected={200}, auth=True, note="inquilinos activos unidad A")
    tenants = json.loads(tenants_payload)
    if not isinstance(tenants, list) or not tenants:
        raise DastError("La unidad A no devolvió inquilinos activos.")
    tenant_b_id = str(tenants[0].get("accountId") or "")
    if not tenant_b_id:
        raise DastError("El inquilino activo no devolvió accountId.")

    # M10: registro y consulta de pagos informativos (HU-055/HU-056).
    http.request(
        "POST", f"/api/v1/unidades/{unit_id}/renta/2026-11/pagos/{tenant_b_id}",
        body={"montoMxn": 6000, "fechaRecepcion": "2026-11-01"},
        token=access_a, expected={201}, auth=True, note="registrar pago renta B")
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/renta/2026-11/pagos",
        token=access_a, expected={200}, auth=True, note="estado de pagos unidad A")

    # M10: vista del inquilino sobre su propia renta (HU-057/HU-058).
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/renta/2026-11/mi-renta",
        token=access_b, expected={200}, auth=True, note="mi renta B")
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/renta/mis-pagos",
        token=access_b, expected={200}, auth=True, note="mis pagos B")

    # M10: resumen mensual de renta, como titular (A) y como inquilino (B) (HU-060/HU-061).
    http.request(
        "GET", "/api/v1/mi-resumen-renta/2026-11",
        token=access_a, expected={200}, auth=True, note="resumen de renta A")
    http.request(
        "GET", "/api/v1/mi-resumen-renta/2026-11",
        token=access_b, expected={200}, auth=True, note="resumen de renta B")

    # M05/M10/M11 (HU-034): pantalla de Resumen del titular.
    http.request(
        "GET", "/api/v1/mi-resumen",
        token=access_a, expected={200}, auth=True, note="mi resumen A")

    # M12 (HU-059): recordatorio de renta, generado al consultar el endpoint.
    http.request(
        "GET", "/api/v1/notificaciones",
        token=access_b, expected={200}, auth=True, note="notificaciones B")

    # M11 (HU-062/063/064/065/066): B reporta una reparación con foto, A la
    # consulta y actualiza su estado; B recibe la notificación del cambio.
    _, reparacion_payload, _ = http.request_multipart(
        "POST", f"/api/v1/unidades/{unit_id}/reparaciones",
        fields={"Titulo": "Fuga de agua", "Descripcion": "Hay una fuga en el baño"},
        files=[("Foto", "fuga.png", "image/png", DAST_PHOTO_PNG)],
        token=access_b, expected={201}, note="crear reporte de reparación B")
    reparacion_id = _response_id(reparacion_payload, "crear reporte de reparación B")
    http.request(
        "GET", f"/api/v1/unidades/{unit_id}/reparaciones",
        token=access_a, expected={200}, auth=True, note="listar reparaciones A")
    http.request(
        "PUT", f"/api/v1/unidades/{unit_id}/reparaciones/{reparacion_id}/estado",
        body={"estado": "EnProceso"},
        token=access_a, expected={200}, auth=True, note="cambiar estado reparación A")
    http.request(
        "GET", "/api/v1/notificaciones",
        token=access_b, expected={200}, auth=True,
        note="notificaciones B tras actualizar reparación")

    http.request(
        "DELETE", f"/api/v1/unidades/{unit_id}/inquilinos/{tenant_b_id}",
        body={"confirmacion": True},
        token=access_a, expected={204}, auth=True, note="baja de inquilino B")
    http.request(
        "POST", "/api/v1/unidades/unirse",
        body={"codigo": invitation_code},
        token=access_b, expected={200}, auth=True, note="reingreso con código B")
    http.request(
        "DELETE", f"/api/v1/unidades/{unit_id}/mi-vinculo",
        body={"confirmacion": True},
        token=access_b, expected={204}, auth=True, note="abandono B")

    # M08: conversación entre B (quien contacta desde la ficha) y A (propietario).
    _, conversation_payload, _ = http.request(
        "POST", f"/api/v1/unidades/{unit_id}/conversaciones",
        token=access_b, expected={200}, auth=True, note="iniciar conversación B")
    conversation_id = str(_json_body(conversation_payload).get("conversacionId") or "")
    if not conversation_id:
        raise DastError("La conversación iniciada por B no devolvió conversacionId.")
    http.request(
        "POST", f"/api/v1/conversaciones/{conversation_id}/mensajes",
        body={"texto": "Hola, ¿sigue disponible?"},
        token=access_b, expected={201}, auth=True, note="enviar mensaje B")
    http.request(
        "GET", f"/api/v1/conversaciones/{conversation_id}/mensajes",
        token=access_a, expected={200}, auth=True, note="listar mensajes A")
    http.request(
        "GET", "/api/v1/conversaciones",
        token=access_a, expected={200}, auth=True, note="listar conversaciones A")

    # M01: recuperación de contraseña con token real capturado por SMTP.
    http.request(
        "POST", "/api/v1/auth/recuperacion/solicitud",
        body={"correo": account_r}, expected={200},
        note="solicitud recuperación R")
    reset_token = wait_for_password_reset_token(mailbox, account_r)
    http.request(
        "POST", "/api/v1/auth/recuperacion/confirmacion",
        body={"token": reset_token, "nuevaContrasena": recovery_password},
        expected={200}, note="confirmación recuperación R")

    messages, records = zap.wait_for_passive(expected_messages=len(http.records))
    report = zap.write_reports(output)
    scan = parse_zap_report(report)
    coverage = build_coverage(operations, http.records)
    headers = security_findings(http.records)

    header_warnings = sum(1 for finding in headers if finding["severity"] == "WARN")
    status = classify_status(
        technical_errors, coverage["missing"], scan["severity_counts"], header_warnings)
    summary = {
        "status": status,
        "target": target,
        "generated_at": generated_at,
        "zap_version": version,
        "zap_image": ZAP_IMAGE_REF,
        "messages_scanned": messages,
        "records_to_scan": records,
        "health": health,
        "coverage": coverage,
        "scan": {key: value for key, value in scan.items() if key != "alerts"},
        "alerts": scan["alerts"],
        "headers": headers,
        "header_warnings": header_warnings,
        "technical_errors": technical_errors,
        "mode": "baseline-passive",
    }
    _write_json(output / "route-coverage.json", coverage)
    _write_json(output / "security-headers.json", headers)
    _write_json(output / "dast-summary.json", summary)
    _write_json(output / "zap-evidence.json", {
        "version": version,
        "image": ZAP_IMAGE_REF,
        "messages": messages,
        "recordsToScan": records,
    })
    markdown = render_markdown(
        status=status,
        target=target,
        zap_version=version,
        zap_image=ZAP_IMAGE_REF,
        generated_at=generated_at,
        health=health,
        coverage=coverage,
        scan=scan,
        headers=headers,
        technical_errors=technical_errors,
    )
    (output / "dast-report.md").write_text(markdown, encoding="utf-8")
    summary_file = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_file:
        with open(summary_file, "a", encoding="utf-8") as file:
            file.write(markdown)

    print(f"DAST status: {status}")
    print(
        "Alertas por severidad: "
        + ", ".join(f"{risk}={scan['severity_counts'].get(risk, 0)}" for risk in RISK_ORDER))
    print(
        f"Cobertura OpenAPI: {coverage['openapi_visited']}/"
        f"{coverage['openapi_operations']}; mensajes={messages}")
    if coverage["missing"]:
        print("Rutas no visitadas: " + ", ".join(coverage["missing"]), file=sys.stderr)
    if status in {"FAIL", "ERROR"}:
        return 1
    return 0


def write_error_report(args: argparse.Namespace, error: Exception) -> None:
    output = Path(OUTPUT_DIR)
    output.mkdir(parents=True, exist_ok=True)
    markdown = "\n".join([
        "# UniHome DAST — OWASP ZAP Baseline pasivo",
        "",
        "- **Estado:** **ERROR**",
        f"- **Objetivo:** `{args.target}`",
        f"- **Imagen:** `{ZAP_IMAGE_REF}`",
        "",
        "## Error técnico",
        "",
        f"- {type(error).__name__}: {error}",
        "",
        "El escaneo no se considera ejecutado ni aprobado.",
        "",
    ])
    (output / "dast-report.md").write_text(markdown, encoding="utf-8")
    (output / "dast-error.txt").write_text(
        f"{type(error).__name__}: {error}\n", encoding="utf-8")
    summary_file = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_file:
        with open(summary_file, "a", encoding="utf-8") as file:
            file.write(markdown)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", required=True)
    parser.add_argument("--proxy", required=True)
    parser.add_argument("--zap-api", required=True)
    parser.add_argument("--zap-api-key", required=True)
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    try:
        return run_scan(args)
    except Exception as error:
        write_error_report(args, error)
        print(f"::error::DAST no completado: {type(error).__name__}: {error}",
              file=sys.stderr)
        return 1


if __name__ == "__main__":  # pragma: no cover - entrada del proceso
    raise SystemExit(main())
