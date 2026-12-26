import base64
import json
import unittest
from unittest.mock import patch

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
                     "response_format": {"schema": {"type": "object",
                         "properties": {"accepted": {"type": "boolean"}}, "required": ["accepted"]}}}
        self.clip = {"type": "video", "data": base64.b64encode(b"clip").decode()}

    def test_maker_routes_only_to_astra(self):
        with patch.object(video_finder, "MAKER_KEY", "test"), \
             patch.object(video_finder, "gemini_request") as google, \
             patch.object(ledger, "reserve_call") as reserve, \
             patch.object(astra, "_send", return_value=completed(accepted=True)) as send:
            result = video_finder.ai_request(self.body, "other")
        self.assertTrue(result["accepted"])
        google.assert_not_called()
        reserve.assert_called_once()
        route, key, payload = send.call_args.args
        self.assertEqual((route, key), ("responses", "test"))
        request = json.loads(payload)
        self.assertEqual(request["model"], "gpt-6.3-astra")
        self.assertFalse(request["store"])
        self.assertFalse(request["text"]["format"]["schema"]["additionalProperties"])
        self.assertNotIn("tools", request)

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
