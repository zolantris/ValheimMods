#!/usr/bin/env python3
"""Unit tests for scripts/sync-translations.py."""

from __future__ import annotations

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

SCRIPT_PATH = Path(__file__).resolve().parent.parent / "translations" / "sync-translations.py"
SPEC = importlib.util.spec_from_file_location("sync_translations", SCRIPT_PATH)
assert SPEC and SPEC.loader
mod = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(mod)

from translations import ollama_client  # noqa: E402


class SyncTranslationsTests(unittest.TestCase):
    def test_extract_tokens_preserves_placeholders_and_tags(self) -> None:
        text = "Speed: {0} <color=yellow>knots</color>\\nNext: %s"
        self.assertEqual(
            mod.extract_tokens(text),
            sorted(["{0}", "<color=yellow>", "</color>", "\\n", "%s"]),
        )

    def test_audit_detects_missing_extra_empty_order_and_token_mismatch(self) -> None:
        source = {
            "k1": "Hello {0}",
            "k2": "World",
            "k3": "Anchored",
            "k4": "Sail",
        }
        target = {
            "k3": "Anchored_tr",
            "k1": "Hola",  # missing {0}
            "k2": "   ",   # empty
            "stale": "Old",
        }
        audit = mod.audit_translation(
            source,
            target,
            Path("Translations/English/mod.json"),
            Path("Translations/Spanish/mod.json"),
            "Spanish",
        )
        self.assertFalse(audit.is_aligned)
        self.assertEqual(audit.missing_keys, ["k4"])
        self.assertEqual(audit.extra_keys, ["stale"])
        self.assertEqual(audit.empty_keys, ["k2"])
        self.assertIn("k1", audit.token_mismatches)
        self.assertTrue(audit.order_mismatch)
        self.assertEqual(audit.needs_translation, ["k4", "k2"])

    def test_align_dictionary_orders_and_prunes(self) -> None:
        source = {"a": "1", "b": "2", "c": "3"}
        target = {"c": "C", "extra": "X", "a": "A"}
        pruned = mod.align_dictionary(source, target, prune=True)
        self.assertEqual(list(pruned.keys()), ["a", "c"])

        kept = mod.align_dictionary(source, target, prune=False)
        self.assertEqual(list(kept.keys()), ["a", "c", "extra"])

    def test_select_ollama_model_uses_highest_tier(self) -> None:
        installed = ["llama3.2:3b", "qwen2.5:7b-instruct", "gemma3:12b"]
        chosen = mod.select_ollama_model(installed)
        self.assertEqual(chosen, "gemma3:12b")

    def test_select_ollama_model_respects_explicit_override(self) -> None:
        self.assertEqual(
            mod.select_ollama_model(["gemma3:12b"], requested_model="custom:latest"),
            "custom:latest",
        )

    def test_select_ollama_model_falls_back_to_first_installed(self) -> None:
        self.assertEqual(
            mod.select_ollama_model(["my-local-model:latest"]),
            "my-local-model:latest",
        )

    def test_select_ollama_model_skips_models_exceeding_gpu_vram(self) -> None:
        gb = 1024 ** 3
        installed = [
            ("qwen3.8:27b", 17 * gb),
            ("qwen2.5-coder:14b", 9 * gb),
            ("qwen2.5-coder:7b", 5 * gb),
        ]
        # On a 16 GB GPU, 17 GB model exceeds VRAM*0.85 (~13.6 GB) -> pick 14b
        chosen_16gb = mod.select_ollama_model(installed, available_vram_bytes=16 * gb)
        self.assertEqual(chosen_16gb, "qwen2.5-coder:14b")

        # On a 24 GB GPU, 17 GB model fits -> pick 27b
        chosen_24gb = mod.select_ollama_model(installed, available_vram_bytes=24 * gb)
        self.assertEqual(chosen_24gb, "qwen3.8:27b")

    def test_select_ollama_model_prefers_general_model_over_coder(self) -> None:
        gb = 1024 ** 3
        installed = [("qwen2.5-coder:14b", 9 * gb), ("qwen2.5:14b", 9 * gb)]
        self.assertEqual(
            mod.select_ollama_model(installed, available_vram_bytes=16 * gb),
            "qwen2.5:14b",
        )
        self.assertTrue(ollama_client.is_coder_model("qwen2.5-coder:14b"))
        self.assertFalse(ollama_client.is_coder_model("qwen2.5:14b"))

    def test_verify_batch_injects_glossary_and_drops_noop_suggestions(self) -> None:
        reply = {
            "k1": {"reason": "Wrong", "suggestion": "Quilla de Barco"},
            "k2": {"reason": "Fine already", "suggestion": "Vela"},
        }
        captured = {}

        class FakeResponse:
            def __enter__(self):
                return self

            def __exit__(self, *exc):
                return False

            def read(self):
                return json.dumps({"message": {"content": json.dumps(reply)}}).encode("utf-8")

        def fake_urlopen(req, timeout=None):
            captured["body"] = json.loads(req.data.decode("utf-8"))
            return FakeResponse()

        batch = {
            "k1": {"source": "Ship Keel", "translation": "Timón de Barco"},
            "k2": {"source": "Sail", "translation": "Vela"},
        }
        with mock.patch.object(ollama_client.urllib.request, "urlopen", side_effect=fake_urlopen):
            issues = ollama_client.verify_batch_ollama(
                batch, "English", "Spanish", "qwen2.5:14b", "http://localhost:11434"
            )

        self.assertEqual(list(issues), ["k1"])
        system_prompt = captured["body"]["messages"][0]["content"]
        self.assertIn("Keel", system_prompt)
        self.assertIn("quilla", system_prompt)

    def test_verify_splits_batch_when_prompt_exceeds_context(self) -> None:
        import urllib.error

        calls = []

        def fake_verify(batch, **kwargs):
            calls.append(sorted(batch))
            if len(batch) > 1:
                raise urllib.error.HTTPError("http://x", 400, "Bad Request", {}, None)
            return {}

        with mock.patch.object(ollama_client, "verify_batch_ollama", side_effect=fake_verify):
            issues = mod.verify_translations_with_ollama(
                source_data={"k1": "Speed", "k2": "Sail"},
                target_data={"k1": "Velocidad", "k2": "Vela"},
                source_lang="English",
                target_lang="Spanish",
                model="gemma3:12b",
                ollama_url="http://localhost:11434",
                batch_size=10,
            )

        self.assertEqual(issues, {})
        self.assertEqual(calls, [["k1", "k2"], ["k1"], ["k2"]])

    def test_verify_request_sets_num_ctx(self) -> None:
        captured = {}

        class FakeResponse:
            def __enter__(self):
                return self

            def __exit__(self, *exc):
                return False

            def read(self):
                return json.dumps({"message": {"content": "{}"}}).encode("utf-8")

        def fake_urlopen(req, timeout=None):
            captured["body"] = json.loads(req.data.decode("utf-8"))
            return FakeResponse()

        with mock.patch.object(ollama_client.urllib.request, "urlopen", side_effect=fake_urlopen):
            ollama_client.verify_batch_ollama(
                {"k1": {"source": "Sail", "translation": "Vela"}},
                "English", "Spanish", "gemma3:12b", "http://localhost:11434",
            )
        self.assertEqual(captured["body"]["options"]["num_ctx"], ollama_client.OLLAMA_NUM_CTX)

    def test_request_is_interruptible_while_ollama_blocks(self) -> None:
        import _thread
        import threading

        release = threading.Event()

        def blocking_urlopen(req, timeout=None):
            release.wait(10)
            raise AssertionError("request should have been abandoned")

        timer = threading.Timer(0.3, _thread.interrupt_main)
        try:
            with mock.patch.object(ollama_client.urllib.request, "urlopen", side_effect=blocking_urlopen):
                timer.start()
                with self.assertRaises(KeyboardInterrupt):
                    ollama_client.verify_batch_ollama(
                        {"k1": {"source": "Sail", "translation": "Vela"}},
                        "English", "Spanish", "gemma3:12b", "http://localhost:11434",
                    )
        finally:
            timer.cancel()
            release.set()

    def test_translate_keys_with_validation_retries_token_mismatch(self) -> None:
        responses = [
            {"k1": "Broken without placeholder", "k2": "Velas"},
            {"k1": "Velocidad {0}"},
        ]

        def fake_translate(**kwargs):
            return responses.pop(0)

        with mock.patch.object(ollama_client, "translate_batch_ollama", side_effect=fake_translate):
            accepted, failed = mod.translate_keys_with_validation(
                missing_map={"k1": "Speed {0}", "k2": "Sails"},
                source_lang="English",
                target_lang="Spanish",
                model="qwen2.5:7b",
                ollama_url="http://localhost:11434",
                batch_size=10,
                max_retries=1,
            )

        self.assertEqual(accepted, {"k2": "Velas", "k1": "Velocidad {0}"})
        self.assertEqual(failed, [])

    def test_verify_translations_with_ollama_flags_issues(self) -> None:
        fake_issues = {
            "k1": {"reason": "Wrong meaning", "suggestion": "Velocidad {0}"}
        }
        with mock.patch.object(ollama_client, "verify_batch_ollama", return_value=fake_issues):
            issues = mod.verify_translations_with_ollama(
                source_data={"k1": "Speed {0}", "k2": "Sail"},
                target_data={"k1": "Comida {0}", "k2": "Vela"},
                source_lang="English",
                target_lang="Spanish",
                model="qwen2.5-coder:14b",
                ollama_url="http://localhost:11434",
                batch_size=10,
            )
        self.assertEqual(issues, fake_issues)

    def test_build_markdown_report_contains_marker_and_commands(self) -> None:
        audit = mod.FileAudit(
            source_path=Path("/repo/src/Mod/Assets/Translations/English/mod.json"),
            target_path=Path("/repo/src/Mod/Assets/Translations/French/mod.json"),
            language="French",
            missing_keys=["k1", "k2"],
            extra_keys=["old"],
        )
        md = mod.build_markdown_report([audit], Path("/repo"))
        self.assertIn(mod.REPORT_MARKER, md)
        self.assertIn("src/Mod/Assets/Translations/French/mod.json", md)
        self.assertIn(r".\mod.ps1 translations --fix", md)

    def test_end_to_end_export_and_import_prunes_and_aligns(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            en_path = root / "src" / "DemoMod" / "Assets" / "Translations" / "English" / "demo.json"
            es_path = root / "src" / "DemoMod" / "Assets" / "Translations" / "Spanish" / "demo.json"
            en_path.parent.mkdir(parents=True)
            es_path.parent.mkdir(parents=True)

            en_path.write_text(
                json.dumps({"a": "Anchor", "b": "Mast {0}"}, indent=2) + "\n",
                encoding="utf-8",
            )
            es_path.write_text(
                json.dumps({"stale": "Viejo", "a": "Ancla"}, indent=2) + "\n",
                encoding="utf-8",
            )

            # Audit should fail (missing b, extra stale)
            self.assertEqual(mod.main(["--root", str(root)]), 1)

            # Export missing keys
            export_file = root / "missing.json"
            self.assertEqual(
                mod.main(["--root", str(root), "--export-missing", str(export_file)]),
                0,
            )
            exported = json.loads(export_file.read_text(encoding="utf-8"))
            rel_key = "src/DemoMod/Assets/Translations/Spanish/demo.json"
            self.assertEqual(exported, {rel_key: {"b": "Mast {0}"}})

            # Fill and import
            exported[rel_key]["b"] = "Mástil {0}"
            export_file.write_text(json.dumps(exported, indent=2), encoding="utf-8")
            self.assertEqual(
                mod.main(["--root", str(root), "--import-file", str(export_file)]),
                0,
            )

            # Now audit should pass and stale key should be pruned
            self.assertEqual(mod.main(["--root", str(root)]), 0)
            final_es = json.loads(es_path.read_text(encoding="utf-8"))
            self.assertEqual(list(final_es.keys()), ["a", "b"])
            self.assertEqual(final_es["b"], "Mástil {0}")

    def test_verify_translations_recovers_from_timeout_by_splitting_batch(self) -> None:
        calls = []

        def fake_verify(batch, **_kwargs):
            calls.append(list(batch.keys()))
            if len(batch) > 1:
                raise TimeoutError("timed out")
            if "b" in batch:
                return {"b": {"reason": "bad", "suggestion": "Better B"}}
            return {}

        with mock.patch("translations.ollama_client.verify_batch_ollama", side_effect=fake_verify):
            issues = mod.verify_translations_with_ollama(
                source_data={"a": "Anchor", "b": "Mast"},
                target_data={"a": "Ancla", "b": "Wrong"},
                source_lang="English",
                target_lang="Spanish",
                model="test-model",
                ollama_url="http://localhost:11434",
                batch_size=2,
            )

        self.assertEqual(calls, [["a", "b"], ["a"], ["b"]])
        self.assertEqual(issues, {"b": {"reason": "bad", "suggestion": "Better B"}})

    def test_translate_keys_recovers_from_timeout_on_retry(self) -> None:
        attempts = {"count": 0}

        def fake_translate(batch, **_kwargs):
            attempts["count"] += 1
            if attempts["count"] == 1:
                raise TimeoutError("timed out")
            return {k: f"ES:{v}" for k, v in batch.items()}

        with mock.patch("translations.ollama_client.translate_batch_ollama", side_effect=fake_translate):
            accepted, failed = mod.translate_keys_with_validation(
                missing_map={"a": "Anchor"},
                source_lang="English",
                target_lang="Spanish",
                model="test-model",
                ollama_url="http://localhost:11434",
                batch_size=1,
                max_retries=1,
            )

        self.assertEqual(attempts["count"], 2)
        self.assertEqual(accepted, {"a": "ES:Anchor"})
        self.assertEqual(failed, [])

    def test_translate_batch_ollama_unwraps_strings_wrapper(self) -> None:
        fake_response = json.dumps(
            {
                "message": {
                    "content": json.dumps({"strings": {"a": "Ancla", "b": "Mástil"}})
                }
            }
        ).encode("utf-8")

        class FakeResp:
            def __enter__(self):
                return self

            def __exit__(self, *args):
                return False

            def read(self):
                return fake_response

        with mock.patch("urllib.request.urlopen", return_value=FakeResp()):
            result = mod.translate_batch_ollama(
                batch={"a": "Anchor", "b": "Mast"},
                source_lang="English",
                target_lang="Spanish",
                model="test-model",
                ollama_url="http://localhost:11434",
            )

        self.assertEqual(result, {"a": "Ancla", "b": "Mástil"})

    def test_fix_verified_translations_rejects_bad_tokens_and_falls_back_to_suggestion(self) -> None:
        entries = {
            "a": {"source": "Speed {0}", "translation": "Comida {0}", "reason": "meaning", "suggestion": "Velocidad {0}"},
            "b": {"source": "Mast", "translation": "Palo", "reason": "term", "suggestion": ""},
        }
        calls = []

        def fake_fix(batch, **_kwargs):
            calls.append(sorted(batch))
            # "a" drops {0}; "b" returns an unchanged translation: both invalid
            return {"a": "Velocidad", "b": "Palo"} if len(calls) == 1 else {"b": "Mástil"}

        with mock.patch.object(ollama_client, "fix_batch_ollama", side_effect=fake_fix):
            fixed, unfixed = ollama_client.fix_verified_translations(
                entries=entries,
                source_lang="English",
                target_lang="Spanish",
                model="test-model",
                ollama_url="http://localhost:11434",
            )

        self.assertEqual(calls, [["a", "b"], ["a", "b"]])
        self.assertEqual(fixed, {"b": "Mástil", "a": "Velocidad {0}"})
        self.assertEqual(unfixed, [])

    def test_verify_writes_report_and_fix_verify_applies_it(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            base = root / "src" / "DemoMod" / "Assets" / "Translations"
            en_path = base / "English" / "demo.json"
            es_path = base / "Spanish" / "demo.json"
            en_path.parent.mkdir(parents=True)
            es_path.parent.mkdir(parents=True)
            en_path.write_text(json.dumps({"a": "Anchor", "b": "Mast {0}"}), encoding="utf-8")
            es_path.write_text(json.dumps({"a": "Ancla", "b": "Palo {0}"}), encoding="utf-8")
            report_path = root / "verify.json"
            rel = "src/DemoMod/Assets/Translations/Spanish/demo.json"
            common = ["--root", str(root), "--verify-file", str(report_path)]

            issues = {"b": {"reason": "wrong term", "suggestion": ""}}
            with mock.patch.object(mod, "list_ollama_models", return_value=[("gemma3:12b", 1)]), \
                    mock.patch.object(mod, "detect_gpu_vram_bytes", return_value=None), \
                    mock.patch.object(ollama_client, "verify_batch_ollama", return_value=issues):
                self.assertEqual(mod.main([*common, "--verify"]), 1)

            report = json.loads(report_path.read_text(encoding="utf-8"))
            self.assertEqual(
                report,
                {rel: {"b": {"source": "Mast {0}", "translation": "Palo {0}", "reason": "wrong term", "suggestion": ""}}},
            )

            with mock.patch.object(mod, "list_ollama_models", return_value=[("gemma3:12b", 1)]), \
                    mock.patch.object(mod, "detect_gpu_vram_bytes", return_value=None), \
                    mock.patch.object(ollama_client, "fix_batch_ollama", return_value={"b": "Mástil {0}"}):
                self.assertEqual(mod.main([*common, "--fix-verify"]), 0)

            self.assertEqual(json.loads(es_path.read_text(encoding="utf-8"))["b"], "Mástil {0}")
            self.assertFalse(report_path.exists())

    def test_fix_verify_skips_entries_edited_since_verify(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            base = root / "src" / "DemoMod" / "Assets" / "Translations"
            (base / "English").mkdir(parents=True)
            (base / "Spanish").mkdir(parents=True)
            (base / "English" / "demo.json").write_text(json.dumps({"a": "Anchor"}), encoding="utf-8")
            es_path = base / "Spanish" / "demo.json"
            es_path.write_text(json.dumps({"a": "Áncora"}), encoding="utf-8")
            report_path = root / "verify.json"
            rel = "src/DemoMod/Assets/Translations/Spanish/demo.json"
            report_path.write_text(
                json.dumps({rel: {"a": {"source": "Anchor", "translation": "Ancle", "reason": "x", "suggestion": ""}}}),
                encoding="utf-8",
            )

            # No Ollama call may happen: the only recorded entry is already resolved.
            with mock.patch.object(ollama_client, "fix_batch_ollama", side_effect=AssertionError("unexpected")):
                code = mod.main(["--root", str(root), "--verify-file", str(report_path), "--fix-verify"])

            self.assertEqual(code, 0)
            self.assertFalse(report_path.exists())
            self.assertEqual(json.loads(es_path.read_text(encoding="utf-8")), {"a": "Áncora"})

    def test_detect_gpu_vram_bytes_uses_windows_registry_64bit_vram(self) -> None:
        gb = 1024 ** 3
        with mock.patch.object(
            ollama_client.subprocess,
            "run",
            side_effect=OSError("no nvidia-smi"),
        ), mock.patch.object(
            ollama_client,
            "_detect_windows_registry_vram_bytes",
            return_value=16 * gb,
        ):
            self.assertEqual(ollama_client.detect_gpu_vram_bytes(), 16 * gb)

        fake_proc = mock.Mock(returncode=0, stdout="8192\n")
        with mock.patch.object(
            ollama_client.subprocess,
            "run",
            return_value=fake_proc,
        ), mock.patch.object(
            ollama_client,
            "_detect_windows_registry_vram_bytes",
            return_value=16 * gb,
        ):
            self.assertEqual(ollama_client.detect_gpu_vram_bytes(), 16 * gb)

    def test_is_length_proportionate_rejects_description_for_short_piece_name(self) -> None:
        self.assertTrue(ollama_client.is_length_proportionate("Hull Rib-Side", "Costado de Casco"))
        self.assertTrue(ollama_client.is_length_proportionate("Ram", "Trompa de ataque"))
        self.assertFalse(
            ollama_client.is_length_proportionate(
                "Hull Rib-Side",
                "Una pieza de costado. Útil para construir cascos realistas.",
            )
        )
        self.assertFalse(
            ollama_client.is_length_proportionate(
                "Hull Rib-Side",
                "Una pieza de costado muy larga que describe todo el casco del barco",
            )
        )

    def test_fix_verified_translations_rejects_overlong_description_and_bad_fallback(self) -> None:
        entries = {
            "valheim_vehicles_hull_rib_side": {
                "source": "Hull Rib-Side",
                "translation": "Costado-Azor",
                "reason": "Incorrect term",
                "suggestion": "Una pieza de costado. Útil para construir cascos realistas.",
            }
        }
        with mock.patch.object(
            ollama_client,
            "fix_batch_ollama",
            return_value={
                "valheim_vehicles_hull_rib_side": "Una pieza de costado. Útil para construir cascos realistas."
            },
        ):
            fixed, unfixed = ollama_client.fix_verified_translations(
                entries=entries,
                source_lang="English",
                target_lang="Spanish",
                model="gemma3:12b",
                ollama_url="http://127.0.0.1:11434",
                max_retries=0,
            )
        self.assertEqual(fixed, {})
        self.assertEqual(unfixed, ["valheim_vehicles_hull_rib_side"])

    def test_verify_deterministically_flags_overlong_title_with_sibling_desc(self) -> None:
        source_data = {
            "valheim_vehicles_hull_rib_side": "Hull Rib-Side",
            "valheim_vehicles_hull_rib_side_desc": "A Hull Rib-Side piece. Useful for building realistic hulls.",
        }
        target_data = {
            "valheim_vehicles_hull_rib_side": "Una pieza de costado. Útil para construir cascos realistas.",
            "valheim_vehicles_hull_rib_side_desc": "Una pieza de costado. Útil para construir cascos realistas.",
        }
        with mock.patch.object(ollama_client, "verify_batch_ollama", return_value={}):
            issues = ollama_client.verify_translations_with_ollama(
                source_data=source_data,
                target_data=target_data,
                source_lang="English",
                target_lang="Spanish",
                model="gemma3:12b",
                ollama_url="http://127.0.0.1:11434",
            )
        self.assertIn("valheim_vehicles_hull_rib_side", issues)
        self.assertIn("valheim_vehicles_hull_rib_side_desc", issues["valheim_vehicles_hull_rib_side"]["reason"])
        self.assertNotIn("valheim_vehicles_hull_rib_side_desc", issues)


if __name__ == "__main__":
    unittest.main()
