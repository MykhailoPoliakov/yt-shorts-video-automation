import base64
import io
import json
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

import astra
import ledger
import video_finder


def completed(**data):
    return {"status": "completed", "output": [
        {"type": "message", "content": [{"type": "output_text", "text": json.dumps(data)}]}
    ]}


class AstraTests(unittest.TestCase):
    def setUp(self):
        self.body = {"input": [{"type": "text", "text": "Test topic"}],
                     "schema": {"type": "object",
                         "properties": {"accepted": {"type": "boolean"}}, "required": ["accepted"]}}
        self.clip = {"type": "video", "data": base64.b64encode(b"clip").decode()}

    def test_requests_go_to_astra(self):
        with patch.object(ledger, "reserve_call") as reserve, \
             patch.object(astra, "_send", return_value=completed(accepted=True)) as send:
            result = video_finder.ai_request(self.body, "test")
        self.assertTrue(result["accepted"])
        reserve.assert_called_once()
        route, key, payload = send.call_args.args
        self.assertEqual((route, key), ("responses", "test"))
        request = json.loads(payload)
        self.assertEqual(request["model"], "gpt-6.3-astra")
        self.assertFalse(request["store"])
        self.assertFalse(request["text"]["format"]["schema"]["additionalProperties"])
        self.assertNotIn("tools", request)

    def test_http_error_details_are_logged_without_the_key(self):
        error = HTTPError("url", 401, "Unauthorized", {}, io.BytesIO(b"Wrong key secret-key or sk-proj-ab*yz"))
        with patch.object(astra, "build_opener") as opener, \
             self.assertLogs(astra.log, "INFO") as logs, self.assertRaises(ledger.FinderError):
            opener.return_value.open.side_effect = error
            astra._send("responses", "secret-key")
        self.assertIn("HTTP 401 Wrong key [redacted] or sk-[redacted]", logs.output[0])

    def test_video_reference_and_cleanup(self):
        self.body["input"].append(self.clip)
        response = completed(accepted=True)
        response["output"][:0] = [
            {"type": "video_read_call", "call_id": "read1"},
            {"type": "video_read_call_output", "call_id": "read1", "output": {"frames": [{"timestamp_seconds": 0}]}},
        ]
        with patch.object(astra, "_send", side_effect=[{"id": "file-test"}, response, {}]) as send:
            self.assertTrue(astra.request(self.body, "test")["accepted"])
        upload, infer, cleanup = send.call_args_list
        self.assertIn(b"expires_after[seconds]", upload.args[2])
        self.assertIn(b"clip", upload.args[2])
        request = json.loads(infer.args[2])
        self.assertEqual(request["tools"][0]["type"], "video_read")
        self.assertEqual(request["input"][0]["content"][0]["file_id"], "file-test")
        self.assertEqual((cleanup.args[0], cleanup.kwargs["method"]), ("files/file-test", "DELETE"))

    def test_no_acceptance_without_video_inspection_and_cleanup_on_error(self):
        self.body["input"].append(self.clip)
        for response in (ledger.FinderError("timeout"), completed(accepted=True)):
            with self.subTest(response=response), \
                 patch.object(astra, "_send", side_effect=[{"id": "file-test"}, response, {}]) as send:
                with self.assertRaises(ledger.FinderError):
                    astra.request(self.body, "test")
                self.assertEqual(send.call_args.kwargs["method"], "DELETE")
