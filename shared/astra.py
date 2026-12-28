"""OpenAI Responses adapter for topics, search queries, clip reviews and metadata."""
import base64
import json
import logging
import re
import time
import uuid
from urllib.error import HTTPError, URLError
from urllib.request import build_opener, HTTPRedirectHandler, Request

if __package__:
    from . import ledger
else:
    import ledger


log = logging.getLogger(__name__)
log.addHandler(logging.NullHandler())


class _NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def _redact(text, key):
    return re.sub(r"sk-[A-Za-z0-9_*-]+", "sk-[redacted]", text.replace(key, "[redacted]"))


def _error_details(error, key):
    try:
        body = error.read(4000).decode("utf-8", "replace")
    except (OSError, AttributeError):
        return ""
    return " ".join(_redact(body, key).split())[:1000]


def _send(path, key, payload=None, content_type="application/json", method="POST"):
    request = Request("https://api.openai.com/v1/" + path, data=payload, method=method,
                      headers={"Authorization": "Bearer " + key, "Content-Type": content_type})
    started = time.monotonic()
    try:
        with build_opener(_NoRedirect).open(request, timeout=240) as response:
            result = json.load(response)
    except HTTPError as exc:
        log.info("%s %s: HTTP %s %s", method, path, exc.code, _error_details(exc, key))
        raise ledger.FinderError(f"OpenAI {path.split('/')[0]} returned HTTP {exc.code}. "
                                 "Check API access and balance.") from None
    except (URLError, OSError, ValueError) as exc:
        log.info("%s %s failed: %s", method, path, _redact(repr(exc), key))
        raise ledger.FinderError("Could not read the OpenAI response.") from None
    log.info("%s %s: %.1fs", method, path, time.monotonic() - started)
    if not isinstance(result, dict):
        raise ledger.FinderError("Invalid OpenAI response.")
    return result


def _upload(key, video):
    boundary = uuid.uuid4().hex
    fields = {"purpose": "user_data", "expires_after[anchor]": "created_at",
              "expires_after[seconds]": "3600"}
    body = "".join(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'
                   for name, value in fields.items())
    body += (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="clip.mp4"\r\n'
             'Content-Type: video/mp4\r\n\r\n')
    data = body.encode() + base64.b64decode(video, validate=True) + f"\r\n--{boundary}--\r\n".encode()
    file_id = _send("files", key, data, "multipart/form-data; boundary=" + boundary).get("id")
    if not isinstance(file_id, str) or not re.fullmatch(r"file-[A-Za-z0-9_-]+", file_id):
        raise ledger.FinderError("OpenAI did not return a video file ID.")
    return file_id


def request(body, key):
    schema = {**body["schema"], "additionalProperties": False}
    content = [{"type": "input_text", "text": item["text"]}
               for item in body["input"] if item["type"] == "text"]
    content += [{"type": "input_image", "image_url": f"data:image/jpeg;base64,{item['data']}"}
                for item in body["input"] if item["type"] == "image"]
    video = next((item for item in body["input"] if item["type"] == "video"), None)
    payload = {
        "model": "gpt-6.3-astra", "store": False, "reasoning": {"effort": "low"},
        "text": {"format": {"type": "json_schema", "name": "maker_result",
                            "schema": schema, "strict": True}},
        "input": [{"role": "user", "content": content}],
    }
    ledger.reserve_call()
    log.info("Request (%s): %.600s", "video review" if video else "text",
             " ".join(item.get("text", "") for item in content))
    file_id = None
    try:
        if video:
            file_id = _upload(key, video["data"])
            payload["tools"] = [{"type": "video_read", "execution": "server"}]
            payload["instructions"] = ("Read the full clip including visuals and audio before answering. "
                                        "Reject it if coverage or language is uncertain.")
            content.insert(0, {"type": "input_video_reference", "execution": "server", "file_id": file_id})
        response = _send("responses", key, json.dumps(payload).encode())
    finally:
        if file_id:
            try:
                _send("files/" + file_id, key, method="DELETE")
            except ledger.FinderError:
                # The upload also has a one-hour expiry if cleanup is interrupted.
                pass
    output = response.get("output")
    usage = response.get("usage")
    if isinstance(usage, dict):
        log.info("Tokens: %s in, %s out", usage.get("input_tokens"), usage.get("output_tokens"))
    if (response.get("status") != "completed" or not isinstance(output, list)
            or not all(isinstance(item, dict) for item in output)):
        log.info("Response status %s: %s", response.get("status"),
                 _redact(str(response.get("error") or response.get("incomplete_details")), key))
        raise ledger.FinderError("Astra did not complete the request.")
    if video:
        # A metadata-only read or diagnostic string isn't a visual review.
        reads = {item["call_id"] for item in output
                 if item.get("type") == "video_read_call" and item.get("call_id")}
        results = [item["output"] for item in output if item.get("type") == "video_read_call_output"
                   and item.get("call_id") in reads and isinstance(item.get("output"), dict)]
        if not any(item.get("frames") for item in results):
            raise ledger.FinderError("Astra returned no evidence of a visual review.")
        if any(item.get("has_audio") for item in results) and not any(item.get("audio") for item in results):
            raise ledger.FinderError("Astra did not inspect the clip's audio.")
    try:
        result = json.loads("".join(part["text"] for item in output if item.get("type") == "message"
                                    for part in item["content"] if part["type"] == "output_text"))
        if not isinstance(result, dict):
            raise ValueError
        log.info("Reply: %s", json.dumps(result, ensure_ascii=False))
        return result
    except (ValueError, KeyError, TypeError, AttributeError):
        raise ledger.FinderError("Astra returned an incomplete result.") from None
