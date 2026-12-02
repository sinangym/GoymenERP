from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest import mock
from xml.sax.saxutils import escape

SPEC = importlib.util.spec_from_file_location(
    "assertion_summary", Path(__file__).resolve().parents[2] / "tools/ci/summarize_trx.py"
)
assert SPEC is not None and SPEC.loader is not None
SUMMARY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SUMMARY)
FQN = "GoymenERP.Tests.ReceiptSqlTests.Records"
FRAME = "   at " + FQN + "() in C:/private-path/private-file.cs:line 123"


class ClosedAssertionDiagnosticsTests(unittest.TestCase):
    def result(self, message="Assert.Equal() Failure: private-data", stack=FRAME, *, outcome="Failed", raw=False, chunk=17):
        source = (
            '<TestRun><Results><UnitTestResult testId="one" outcome="' + outcome + '">'
            '<Output><ErrorInfo><Message>' + (message if raw else escape(message)) + '</Message>'
            '<StackTrace>' + (stack if raw else escape(stack)) + '</StackTrace></ErrorInfo></Output>'
            '</UnitTestResult></Results><TestDefinitions><UnitTest id="one">'
            '<TestMethod className="GoymenERP.Tests.ReceiptSqlTests" name="Records" />'
            '</UnitTest></TestDefinitions></TestRun>'
        )
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "result.trx"
            path.write_text(source, encoding="utf-8")
            with mock.patch.object(SUMMARY, "STREAM_CHUNK_BYTES", chunk):
                result = SUMMARY.build_summary([path], "a" * 40, "b" * 40, "sql-c", "native-failure", 50)
        encoded = json.dumps(result)
        for private in ("private-path", "private-file", "private-data", "12345678901234567890", "ClientConnectionId"):
            self.assertNotIn(private, encoded)
        self.assertEqual(2, result["schemaVersion"])
        self.assertEqual("unknown", result["groupCompleteness"])
        self.assertEqual("not_evaluated", result["jobAcceptance"])
        return result

    def group(self, *args, **kwargs):
        groups = self.result(*args, **kwargs)["failureGroups"]
        return groups[0] if groups else {}

    def test_closed_assertion_names_and_exact_frame_survive_chunk_boundaries(self):
        for kind in SUMMARY.ASSERTION_KINDS:
            with self.subTest(kind=kind):
                group = self.group("Assert." + kind + "() Failure: private-data", chunk=1)
                self.assertEqual(kind, group["assertionKind"])
                self.assertEqual(123, group["sourceLine"])
                self.assertEqual(1, group["count"])

    def test_unknown_or_multiple_assertion_names_remain_closed(self):
        for message in ("Assert.PrivateThing() Failure: private-data", "Assert.Equal() Failure: x\nAssert.Single() Failure: y", "Assert.Equal(secret) Failure: private-data"):
            self.assertEqual("unknown", self.group(message)["assertionKind"])

    def test_unrelated_message_is_not_labeled_an_assertion(self):
        group = self.group("private-data ClientConnectionId:12345678901234567890", stack="")
        self.assertNotIn("assertionKind", group)
        self.assertNotIn("sourceLine", group)

    def test_foreign_or_noncanonical_frame_never_emits_line(self):
        for stack in (FRAME.replace("ReceiptSqlTests", "ReceiptSqlTestsOther"), FRAME.replace("123", "0123"), FRAME.replace("123", "0"), FRAME.replace("123", "12345678901234567890"), FRAME + " trailing-private-data", "private-data:line 123"):
            with self.subTest(stack=stack):
                self.assertNotIn("sourceLine", self.group(stack=stack))

    def test_multiple_matching_frames_are_ambiguous_even_if_one_is_malformed(self):
        for stack in (FRAME + "\n" + FRAME, FRAME + "\n" + FRAME.replace("123", "0123")):
            self.assertNotIn("sourceLine", self.group(stack=stack))

    def test_other_frames_do_not_hide_one_exact_frame(self):
        stack = "   at GoymenERP.Private.Helper() in /private-path/other.cs:line 987\n" + FRAME
        self.assertEqual(123, self.group(stack=stack)["sourceLine"])

    def test_overflow_and_nested_markup_omit_untrusted_projections(self):
        group = self.group("Assert.Equal() Failure: " + "x" * 16384, FRAME + "\n" + "x" * 16384)
        self.assertNotIn("assertionKind", group)
        self.assertNotIn("sourceLine", group)
        group = self.group("<Foreign>Assert.Equal() Failure: private-data</Foreign>", "<Foreign>" + escape(FRAME) + "</Foreign>", raw=True)
        self.assertNotIn("assertionKind", group)
        self.assertNotIn("sourceLine", group)

    def test_continued_overflow_storage_is_bounded_and_duplicate_stacks_are_ambiguous(self):
        collector = SUMMARY.ResultCollector({"one": FQN})
        collector.start("UnitTestResult", {"testId": "one", "outcome": "Failed"}, 1)
        collector.start("Output", {}, 2)
        collector.start("ErrorInfo", {}, 3)
        collector.start("StackTrace", {}, 4)
        collector.data("x" * SUMMARY.MAX_DIAGNOSTIC_SCAN_CHARS)
        for _ in range(10000):
            collector.data("private-data")
            collector.data("")
        self.assertEqual(1, len(collector.stack_parts))
        self.assertEqual(SUMMARY.MAX_DIAGNOSTIC_SCAN_CHARS, collector.stack_chars)
        self.assertTrue(collector.stack_rejected)
        collector.end("StackTrace", 4)
        self.assertIsNone(collector.source_line)
        # A second exact frame cannot override an overflowed/earlier stack.
        collector.start("StackTrace", {}, 4)
        collector.data(FRAME)
        collector.end("StackTrace", 4)
        self.assertIsNone(collector.source_line)
        duplicate = SUMMARY.ResultCollector({"one": FQN})
        duplicate.start("UnitTestResult", {"testId": "one", "outcome": "Failed"}, 1)
        duplicate.start("Output", {}, 2)
        duplicate.start("ErrorInfo", {}, 3)
        for _ in range(2):
            duplicate.start("StackTrace", {}, 4)
            duplicate.data(FRAME)
            duplicate.end("StackTrace", 4)
        self.assertIsNone(duplicate.source_line)

    def test_passed_and_skipped_outcomes_cannot_supply_diagnostics(self):
        for outcome in ("Passed", "NotExecuted", "Skipped"):
            result = self.result(outcome=outcome)
            self.assertEqual([], result["failureGroups"])
            self.assertEqual(0, result["totals"]["failed"])

    def test_reviewed_exception_headers_emit_only_closed_aliases(self):
        for exception, alias in SUMMARY.EXCEPTION_KINDS.items():
            with self.subTest(exception=exception):
                group = self.group(exception + " : private-data", stack="", chunk=1)
                self.assertEqual(alias, group["exceptionKind"])
        group = self.group("\n ---> Microsoft.Data.SqlClient.SqlException (0x80131904): private-data", stack="")
        self.assertEqual("sql_client", group["exceptionKind"])

    def test_native_delegation_stages_and_work_decision_alias_never_export_exception_data(self):
        private = "DO_NOT_EXPORT SELECT * FROM private_table actor=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee recipient=secret@example.test"
        for code in SUMMARY.NATIVE_DELEGATION_DIAGNOSTIC_CODES:
            for chunk in (1, 17, 1024):
                with self.subTest(code=code, chunk=chunk):
                    message = ("System.InvalidOperationException : CI_SAFE_DIAGNOSTIC:" + code + " " + private
                               + "\n---- GoymenERP.Api.WorkRuntime.WorkDecisionException : " + private)
                    group = self.group(message, stack="", chunk=chunk)
                    self.assertEqual(code, group["diagnosticCode"])
                    self.assertEqual("invalid_operation", group["exceptionKind"])
                    self.assertEqual("work_decision", group["causeKind"])
                    encoded = json.dumps(group)
                    for value in ("DO_NOT_EXPORT", "SELECT", "private_table", "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "secret@example.test"):
                        self.assertNotIn(value, encoded)
        for bad in ("native_delegation_lock_probe_0", "native_delegation_lock_probe_14", "native_delegation_lock_probe_01",
                    "native_delegation_seed_private", "native_delegation_work_migrate_private"):
            self.assertNotIn("diagnosticCode", self.group("CI_SAFE_DIAGNOSTIC:" + bad, stack=""))
        for name in ("Other.GoymenERP.Api.WorkRuntime.WorkDecisionException", "GoymenERP.Api.WorkRuntime.WorkDecisionExceptionOtherException"):
            self.assertEqual("unknown", self.group(name + " : " + private, stack="")["exceptionKind"])

    def test_passed_or_skipped_native_delegation_markers_and_private_exceptions_are_not_diagnostics(self):
        message = "GoymenERP.Api.WorkRuntime.WorkDecisionException : CI_SAFE_DIAGNOSTIC:native_delegation_seed DO_NOT_EXPORT"
        for outcome in ("Passed", "Skipped"):
            self.assertEqual({}, self.group(message, stack="", outcome=outcome))

    def test_unknown_header_is_closed_and_later_quoted_headers_are_ignored(self):
        group = self.group("Private.SecretException: private-data", stack="")
        self.assertEqual("unknown", group["exceptionKind"])
        self.assertNotIn("Private", json.dumps(group))
        for message in ("private-data\nSystem.InvalidOperationException: private-data", "prefix System.InvalidOperationException: private-data", "Assert.Equal() Failure: System.InvalidOperationException: private-data"):
            self.assertNotIn("exceptionKind", self.group(message, stack=""))

    def test_exception_header_must_have_exact_reviewed_name(self):
        for header in ("System.InvalidOperationExceptionOtherException", "Other.System.InvalidOperationException", "System.InvalidOperationExceptionExtraException"):
            self.assertEqual("unknown", self.group(header + ": private-data", stack="")["exceptionKind"])

    def test_exception_overflow_markup_and_passed_results_are_ignored(self):
        self.assertNotIn("exceptionKind", self.group("System.InvalidOperationException: " + "x" * 16384, stack=""))
        self.assertNotIn("exceptionKind", self.group("<Foreign>System.InvalidOperationException: private-data</Foreign>", stack="", raw=True))
        for outcome in ("Passed", "Skipped"):
            self.assertEqual({}, self.group("System.InvalidOperationException: private-data", stack="", outcome=outcome))

    def test_xunit_linear_causes_emit_only_the_closed_leaf_and_keep_outer_semantics(self):
        # xunit 2.9.3 src/common/ExceptionUtility.cs GetMessage prefixes level * "----".
        message = ("Private.ServiceException : private-data\n"
                   "---- Private.StoreException : private-data\n"
                   "-------- Private.NativeLostRace : private-data\n"
                   "------------ Microsoft.EntityFrameworkCore.DbUpdateException : private-data\n"
                   "---------------- Microsoft.Data.SqlClient.SqlException : private-data")
        for chunk in (1, 17, 1024):
            group = self.group(message, stack="", chunk=chunk)
            self.assertEqual("unknown", group["exceptionKind"])
            self.assertEqual("sql_client", group["causeKind"])
            self.assertNotIn("Private", json.dumps(group))
        for exception, alias in SUMMARY.EXCEPTION_KINDS.items():
            group = self.group("Private.WrapperException : private-data\n---- " + exception + " : private-data", stack="")
            self.assertEqual(alias, group["causeKind"])

    def test_cause_header_requires_one_complete_canonical_linear_hierarchy(self):
        root = "Private.WrapperException : private-data\n"
        child = "---- System.InvalidOperationException : private-data"
        for tail in (
            child + "\n---- System.TimeoutException : private-data",  # sibling
            "-------- System.TimeoutException : private-data",  # missing parent
            child + "\n------------ System.TimeoutException : private-data",  # gap
            child + "\n-------- System.InvalidOperationException : private-data",  # duplicate type
            "---- Private.WrapperException : private-data",  # duplicate root
            " ---- System.TimeoutException : private-data",  # noncanonical indentation
            "\t---- System.TimeoutException : private-data",
            "----- System.TimeoutException : private-data",
            "----System.TimeoutException : private-data",
            "---- System.TimeoutException extra-private-data : private-data",
            "---- System.TimeoutException: private-data",  # xUnit requires spaced separator
            "---- System.TimeoutException (0x80131505) : private-data",
            "---- Private.SecretException : private-data",  # unknown leaf
            child + "\n-------- Private.SecretException : private-data",  # never keep earlier known alias
            child + "\n ---> System.TimeoutException: private-data",  # mixed format
            " ---> System.TimeoutException: private-data",  # unsupported ToString format
            child + "\nSystem.TimeoutException : private-data",  # duplicate root header
            child + "\nPrivate.NativeLostRace : private-data",  # opaque second root
            child + "\nprivate-data\u0085",  # control text
            child + "\nprivate-data\u202e",  # direction control
        ):
            with self.subTest(tail=tail):
                self.assertEqual("unknown", self.group(root + tail, stack="")["causeKind"])
        self.assertNotIn("causeKind", self.group("private-data\n" + child, stack=""))
        self.assertNotIn("causeKind", self.group("System.TimeoutException : private-data", stack=""))

    def test_cause_chain_is_bounded_and_overflow_or_markup_never_exports_a_leaf(self):
        names = ["Private.Wrapper" + str(index) + "Exception" for index in range(8)]
        def chain(count):
            return "\n".join("----" * depth + (" " if depth else "") + names[depth] + " : private-data" for depth in range(count - 1)) + "\n" + "----" * (count - 1) + " System.TimeoutException : private-data"
        self.assertEqual("timeout", self.group(chain(8), stack="")["causeKind"])
        self.assertEqual("unknown", self.group(chain(9), stack="")["causeKind"])
        message = "Private.WrapperException : private-data\n---- System.TimeoutException : private-data"
        self.assertNotIn("causeKind", self.group(message + "x" * 16384, stack=""))
        self.assertNotIn("causeKind", self.group("<Foreign>" + message + "</Foreign>", stack="", raw=True))
        self.assertNotIn("causeKind", self.group(message.replace("----", "<Foreign>----</Foreign>"), stack="", raw=True))
        for outcome in ("Passed", "Skipped"):
            self.assertNotIn("causeKind", self.group(message, stack="", outcome=outcome))

    def test_duplicate_messages_omit_cause_even_after_a_valid_first_message(self):
        collector = SUMMARY.ResultCollector({"one": FQN})
        collector.start("UnitTestResult", {"testId": "one", "outcome": "Failed"}, 1)
        collector.start("Output", {}, 2); collector.start("ErrorInfo", {}, 3)
        for _ in range(2):
            collector.start("Message", {}, 4)
            collector.data("Private.WrapperException : private-data\n---- System.TimeoutException : private-data")
            collector.end("Message", 4)
        self.assertIsNone(collector.cause_kind)

    def test_closed_cause_is_part_of_the_failure_group_identity(self):
        collector = SUMMARY.ResultCollector({"one": FQN})
        for exception in ("System.TimeoutException", "System.FormatException", "System.TimeoutException"):
            collector.start("UnitTestResult", {"testId": "one", "outcome": "Failed"}, 1)
            collector.start("Output", {}, 2); collector.start("ErrorInfo", {}, 3)
            collector.start("Message", {}, 4)
            collector.data("Private.WrapperException : private-data\n---- " + exception + " : private-data")
            collector.end("Message", 4); collector.end("ErrorInfo", 3)
            collector.end("Output", 2); collector.end("UnitTestResult", 1)
        self.assertEqual(2, len(collector.failures))
        self.assertEqual({"timeout": 2, "format": 1}, {key[9]: count for key, count in collector.failures.items()})
        self.assertTrue(all(key[6] == "unknown" for key in collector.failures))

    def test_unique_same_class_helper_emits_scope_and_line_but_never_helper_name(self):
        frame = FRAME.replace("Records()", "PrivateHelperIdentifier()")
        group = self.group(stack=frame)
        self.assertEqual(123, group["sourceLine"])
        self.assertEqual("same_test_class_helper", group["sourceFrameScope"])
        self.assertNotIn("PrivateHelperIdentifier", json.dumps(group))

    def test_exact_test_frame_has_precedence_over_helpers(self):
        stack = FRAME.replace("Records()", "Helper()") + "\n" + FRAME
        group = self.group(stack=stack)
        self.assertEqual(123, group["sourceLine"])
        self.assertEqual("exact_test_method", group["sourceFrameScope"])

    def test_multiple_or_invalid_same_class_helpers_are_omitted(self):
        helper = FRAME.replace("Records()", "Helper()")
        for stack in (helper + "\n" + helper, helper + "\n" + helper.replace("123", "0123"), helper.replace("Helper", "Helper12345678901234567890" ) + " trailing", helper.replace("Helper", "Helper\u0131"), helper.replace("123", "0123")):
            group = self.group(stack=stack)
            self.assertNotIn("sourceLine", group)
            self.assertNotIn("sourceFrameScope", group)

    def test_multiple_canonical_helpers_choose_first_but_are_bounded(self):
        first = FRAME.replace("Records()", "FirstPrivateHelper()")
        second = FRAME.replace("Records()", "SecondPrivateHelper()").replace("123", "456")
        group = self.group(stack=first + "\n" + second)
        self.assertEqual(123, group["sourceLine"])
        self.assertEqual("same_test_class_helper", group["sourceFrameScope"])
        self.assertNotIn("PrivateHelper", json.dumps(group))
        self.assertEqual(456, self.group(stack=second + "\n" + first)["sourceLine"])
        many = "\n".join(FRAME.replace("Records()", "Helper" + str(n) + "()") for n in range(9))
        self.assertNotIn("sourceLine", self.group(stack=many))
        eight = "\n".join(FRAME.replace("Records()", "Helper" + str(n) + "()") for n in range(8))
        self.assertEqual(123, self.group(stack=eight)["sourceLine"])

    def test_finance_setup_markers_are_closed_and_unknown_suffix_is_ignored(self):
        codes = ("finance_command_startup_health", "finance_command_startup_migrate", "finance_command_startup_document_numbers",
                 "inventory_return_stock_arrange", "inventory_return_stock_stage", "inventory_return_stock_replay",
                 "work_delegation_arrange", "work_delegation_create", "work_delegation_revoke")
        for code in codes:
            self.assertEqual(code, self.group("CI_SAFE_DIAGNOSTIC:" + code, stack="")["diagnosticCode"])
            self.assertNotIn("diagnosticCode", self.group("CI_SAFE_DIAGNOSTIC:" + code + "_private", stack=""))

    def test_invalid_exact_test_frame_cannot_fall_back_to_helper(self):
        group = self.group(stack=FRAME.replace("123", "0123") + "\n" + FRAME.replace("Records()", "Helper()"))
        self.assertNotIn("sourceLine", group)
        self.assertNotIn("sourceFrameScope", group)

    def test_real_tracked_repository_frame_redacts_private_prefix_and_method(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/InventoryCustomerReturnSqlServerRelationalAcceptanceTests.cs"
        frame = " at PrivateMethodOwner.PrivateMethod() in /private-path/checkout/" + relative + ":line 1"
        group = self.group(stack=frame)
        self.assertEqual(relative, group["sourcePath"])
        self.assertEqual(1, group["sourceLine"])
        self.assertEqual("repository_source", group["sourceFrameScope"])
        self.assertNotIn("PrivateMethod", json.dumps(group))
        windows = frame.replace("/private-path/checkout/", "C:\\private-path\\checkout\\").replace("/", "\\")
        self.assertEqual(relative, self.group(stack=windows)["sourcePath"])

    def test_inner_message_repository_frame_precedes_outer_stack(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/InventoryCustomerReturnSqlServerRelationalAcceptanceTests.cs"
        frame = " at PrivateMethodOwner.PrivateMethod() in /private-path/checkout/" + relative + ":line 1"
        group = self.group("System.InvalidOperationException: private-data\n" + frame, stack=FRAME)
        self.assertEqual(relative, group["sourcePath"])
        self.assertEqual("repository_message_frame", group["sourceFrameScope"])
        self.assertEqual(1, group["sourceLine"])

    def test_repository_projection_uses_first_valid_source_frame_and_caps_frame_count(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/InventoryCustomerReturnSqlServerRelationalAcceptanceTests.cs"
        first = " at Other.First() in /private-path/" + relative + ":line 1"
        second = " at Other.Second() in /private-path/" + relative + ":line 2"
        self.assertEqual(1, self.group(stack=first + "\n" + second)["sourceLine"])
        self.assertEqual(2, self.group(stack=second + "\n" + first)["sourceLine"])
        missing = " at Other.Missing() in /private-path/tests/UntrackedPrivate.cs:line 1"
        self.assertEqual(relative, self.group(stack=missing + "\n" + first)["sourcePath"])
        self.assertNotIn("sourcePath", self.group(stack="\n".join([first] * 9)))

    def test_repository_projection_rejects_traversal_nonexistent_outside_and_oversized_line(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/InventoryCustomerReturnSqlServerRelationalAcceptanceTests.cs"
        for path, line in (("tests/../" + relative, "1"), ("tests/UntrackedPrivate.cs", "1"), ("outside/Public.cs", "1"), ("/src/Other.cs", "1"), (relative, "999999"), (relative, "01"), (relative, "12345678901234567890"), ("tests/C:/" + relative, "1")):
            with self.subTest(path=path, line=line):
                group = self.group(stack=" at Other.Method() in /private-path/" + path + ":line " + line)
                self.assertNotIn("sourcePath", group)

    def test_repository_projection_requires_tracked_file_and_safe_resolved_target(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            relative = "tests/Public.cs"
            candidate = root / relative
            candidate.parent.mkdir()
            candidate.write_text("public class Public {}\n", encoding="utf-8")
            with mock.patch.object(SUMMARY, "REPOSITORY_ROOT", root):
                resolver = SUMMARY.RepositorySourceResolver()
                # Existing but untracked files do not become public source evidence.
                with mock.patch.object(SUMMARY.subprocess, "run", return_value=mock.Mock(returncode=1)):
                    self.assertIsNone(resolver.frame(" at Other.Method() in /private-path/" + relative + ":line 1"))
                resolver = SUMMARY.RepositorySourceResolver()
                original = Path.resolve
                outside = root.parent / "outside-private.cs"
                def resolve(path, *args, **kwargs):
                    return outside if path == candidate else original(path, *args, **kwargs)
                # Model the resolved target of a symlink escaping the repository.
                with mock.patch.object(Path, "resolve", resolve), mock.patch.object(SUMMARY.subprocess, "run") as git:
                    self.assertIsNone(resolver.frame(" at Other.Method() in /private-path/" + relative + ":line 1"))
                    git.assert_not_called()

    def test_repository_projection_has_file_lookup_and_time_bounds(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            candidate = root / "tests/Public.cs"
            candidate.parent.mkdir()
            candidate.write_text("one\ntwo\n", encoding="utf-8")
            frame = " at Other.Method() in /private-path/tests/Public.cs:line 2"
            with mock.patch.object(SUMMARY, "REPOSITORY_ROOT", root):
                resolver = SUMMARY.RepositorySourceResolver()
                with mock.patch.object(SUMMARY.subprocess, "run", return_value=mock.Mock(returncode=0)) as git:
                    self.assertEqual(("tests/Public.cs", 2), resolver.frame(frame))
                    self.assertEqual(("tests/Public.cs", 2), resolver.frame(frame))
                    self.assertEqual(1, git.call_count)
                resolver = SUMMARY.RepositorySourceResolver()
                resolver.lookup_seconds = 5.0
                with mock.patch.object(SUMMARY.subprocess, "run") as git:
                    self.assertIsNone(resolver.frame(frame))
                    git.assert_not_called()
                resolver = SUMMARY.RepositorySourceResolver()
                with mock.patch.object(SUMMARY, "MAX_SOURCE_FILE_BYTES", 1), mock.patch.object(SUMMARY.subprocess, "run") as git:
                    self.assertIsNone(resolver.frame(frame))
                    git.assert_not_called()
                resolver = SUMMARY.RepositorySourceResolver()
                with mock.patch.object(SUMMARY, "MAX_SOURCE_PATH_LOOKUPS", 0), mock.patch.object(SUMMARY.subprocess, "run") as git:
                    self.assertIsNone(resolver.frame(frame))
                    git.assert_not_called()

    def test_repository_frames_remain_closed_on_overflow_and_duplicate_stack_or_message(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/InventoryCustomerReturnSqlServerRelationalAcceptanceTests.cs"
        frame = " at Other.Method() in /private-path/" + relative + ":line 1"
        self.assertNotIn("sourcePath", self.group(stack=frame + "\n" + "x" * 16384))
        self.assertNotIn("sourcePath", self.group("System.InvalidOperationException: private-data\n" + frame + "\n" + "x" * 16384, stack=""))
        for element in ("StackTrace", "Message"):
            collector = SUMMARY.ResultCollector({"one": FQN})
            collector.start("UnitTestResult", {"testId": "one", "outcome": "Failed"}, 1)
            collector.start("Output", {}, 2)
            collector.start("ErrorInfo", {}, 3)
            for _ in range(2):
                collector.start(element, {}, 4)
                collector.data(frame)
                collector.end(element, 4)
            collector.end("ErrorInfo", 3)
            collector.end("Output", 2)
            collector.end("UnitTestResult", 1)
            self.assertTrue(all(key[-1] is None for key in collector.failures))

    def test_sql_and_existing_marker_are_preserved_with_assertion_metadata(self):
        message = ("CI_SAFE_DIAGNOSTIC:mfg_customer_arrange\nAssert.Single() Failure: private-data\n"
                   "Microsoft.Data.SqlClient.SqlException (0x80131904)\nError Number:468,State:9,Class:16")
        group = self.group(message)
        self.assertEqual("mfg_customer_arrange", group["diagnosticCode"])
        self.assertEqual("sql_error_468", group["sqlErrorCode"])
        self.assertEqual("Single", group["assertionKind"])
        self.assertEqual(123, group["sourceLine"])


class SourceBackedHttpStatusTests(unittest.TestCase):
    MESSAGE = "Assert.Equal() Failure: Values differ\nExpected: Created\nActual:   Forbidden"
    SOURCE = "Assert.Equal(HttpStatusCode.Created, response.StatusCode);\n"

    def summarize(self, messages=None, *, source=SOURCE, line=1, stack=None, raw=False, chunk=1, limit=200):
        messages = messages if messages is not None else [self.MESSAGE]
        frame = stack if stack is not None else " at Private.Owner() in /private-path/tests/Public.cs:line " + str(line)
        results = "".join(
            '<UnitTestResult testId="one" outcome="Failed"><Output><ErrorInfo><Message>'
            + (message if raw else escape(message)) + '</Message><StackTrace>'
            + escape(frame) + '</StackTrace></ErrorInfo></Output></UnitTestResult>' for message in messages
        )
        xml = ('<TestRun><Results>' + results + '</Results><TestDefinitions><UnitTest id="one">'
               '<TestMethod className="GoymenERP.Tests.HttpTests" name="Records" />'
               '</UnitTest></TestDefinitions></TestRun>')
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "tests").mkdir()
            (root / "tests/Public.cs").write_text(source, encoding="utf-8")
            trx = root / "result.trx"
            # Preserve intentional CRLF test bytes; Windows text translation would
            # turn an existing CRLF into CRCRLF before XML newline normalization.
            trx.write_bytes(xml.encode("utf-8"))
            with mock.patch.object(SUMMARY, "REPOSITORY_ROOT", root), \
                 mock.patch.object(SUMMARY, "STREAM_CHUNK_BYTES", chunk), \
                 mock.patch.object(SUMMARY.subprocess, "run", return_value=mock.Mock(returncode=0)):
                summary = SUMMARY.build_summary([trx], "a" * 40, "b" * 40, "sql-a", "test-suite", limit)
        encoded = json.dumps(summary)
        for private in ("Private.Owner", "private-path", "private-data", "12345678901234567890"):
            self.assertNotIn(private, encoded)
        self.assertEqual(2, summary["schemaVersion"])
        self.assertEqual("unknown", summary["groupCompleteness"])
        self.assertEqual("not_evaluated", summary["jobAcceptance"])
        return summary

    def assert_closed(self, *args, **kwargs):
        for group in self.summarize(*args, **kwargs)["failureGroups"]:
            self.assertNotIn("httpExpectedStatus", group)
            self.assertNotIn("httpActualStatus", group)

    def test_static_http_assertion_and_exact_enum_message_emit_only_closed_integer_pair(self):
        for ending in ("", "\n", "\r\n"):
            group = self.summarize([self.MESSAGE.replace("\n", "\r\n") + ending])["failureGroups"][0]
            self.assertEqual((201, 403), (group["httpExpectedStatus"], group["httpActualStatus"]))
            self.assertEqual("Equal", group["assertionKind"])
            self.assertEqual(("tests/Public.cs", 1, "repository_source"),
                             (group["sourcePath"], group["sourceLine"], group["sourceFrameScope"]))
        self.assertTrue(all(100 <= value <= 599 for value in SUMMARY.HTTP_STATUS_CODES.values()))

    def test_four_line_assertion_can_contain_await_and_nested_call_arguments(self):
        source = ('Assert.Equal(\n    HttpStatusCode.Created,\n'
                  '    (await client.SendAsync(Request("private-data", item))).StatusCode\n);\n')
        group = self.summarize(source=source)["failureGroups"][0]
        self.assertEqual(403, group["httpActualStatus"])
        self.assert_closed(source=source.replace(');\n', '\n);\n'))

    def test_financial_numeric_unknown_or_unproved_expected_values_are_never_projected(self):
        for message in (
            self.MESSAGE.replace("Created", "201"), self.MESSAGE.replace("Forbidden", "403"),
            self.MESSAGE.replace("Created", "12345678901234567890"),
            self.MESSAGE.replace("Forbidden", "PrivateStatus"), self.MESSAGE.replace("Created", "OK"),
            self.MESSAGE.replace("Forbidden", "Created"), self.MESSAGE + "\nprivate-data",
            self.MESSAGE + "\n" + self.MESSAGE, "private-data\n" + self.MESSAGE,
            self.MESSAGE.replace("Actual:   ", "Actual: "),
        ):
            with self.subTest(message_shape=message[:30]):
                self.assert_closed([message])
        for source in (
            "Assert.Equal(201, amount.StatusCode);\n", "Assert.Equal(HttpStatusCode.OK, response.StatusCode);\n",
            "Assert.Equal(HttpStatusCode.Created, invoice.Amount);\n", "Assert.Equal(expected, response.StatusCode);\n",
            "Other.Assert.Equal(HttpStatusCode.Created, response.StatusCode);\n",
            self.SOURCE + self.SOURCE, "Assert.True(condition);\n" + self.SOURCE,
            self.SOURCE.replace("response.StatusCode", "response.StatusCode, comparer"),
            self.SOURCE.replace("response.StatusCode", "response.StatusCode + 0"),
        ):
            with self.subTest(source_shape=source[:40]):
                self.assert_closed(source=source)

    def test_comments_literals_preprocessor_and_unfinished_source_cannot_supply_proof(self):
        for source, line in (
            ("// " + self.SOURCE, 1), ("/*\n" + self.SOURCE + "*/\n", 2),
            ('var value = """\n' + self.SOURCE + '""";\n', 2),
            ('var value = @"\n' + self.SOURCE + '";\n', 2),
            ('var value = $"""\n' + self.SOURCE + '""";\n', 2),
            ('#if PRIVATE\n' + self.SOURCE + '#endif\n', 2),
            ("/* private-data\n" + self.SOURCE, 2),
        ):
            with self.subTest(line=line, prefix=source[:10]):
                self.assert_closed(source=source, line=line)
        # Ordinary/interpolated literals above a genuine assertion are masked, not searched.
        prefix = 'var a = $"{Request("private-data", 1)}"; // fake Assert.Equal(1, 2)\n'
        group = self.summarize(source=prefix + self.SOURCE, line=2)["failureGroups"][0]
        self.assertEqual(201, group["httpExpectedStatus"])

    def test_first_valid_source_frame_is_required_and_later_http_assertion_is_not_substituted(self):
        first = " at Private.First() in /private-path/tests/Public.cs:line 1"
        second = " at Private.Second() in /private-path/tests/Public.cs:line 2"
        self.assert_closed(source="Assert.True(condition);\n" + self.SOURCE, stack=first + "\n" + second)
        self.assert_closed(stack=FRAME)
        self.assert_closed(stack=first.replace("tests/Public.cs", "tests/UntrackedPrivate.cs"))

    def test_nested_duplicate_overflow_or_repeated_stack_xml_denies_http_values(self):
        for message in (
            self.MESSAGE.replace("Forbidden", "<Private>Forbidden</Private>"),
            self.MESSAGE + '</Message><Message>' + self.MESSAGE,
            self.MESSAGE + '</Message><StackTrace>private-data</StackTrace><Message>' + self.MESSAGE,
        ):
            self.assert_closed([message], raw=True)
        self.assert_closed([self.MESSAGE + " " * SUMMARY.MAX_DIAGNOSTIC_SCAN_CHARS])
        with mock.patch.object(SUMMARY, "MAX_DIAGNOSTIC_SCAN_CHARS", len(self.MESSAGE) - 1):
            self.assert_closed()
        with mock.patch.object(SUMMARY, "MAX_HTTP_SOURCE_LOOKUPS", 0):
            self.assert_closed()

    def test_http_status_pairs_participate_in_grouping_and_sorting(self):
        messages = [self.MESSAGE, self.MESSAGE.replace("Forbidden", "Conflict"), self.MESSAGE]
        groups = self.summarize(messages)["failureGroups"]
        self.assertEqual([(403, 2), (409, 1)], [(group["httpActualStatus"], group["count"]) for group in groups])

    def test_default_cap_200_preserves_explicit_50_and_never_changes_scope(self):
        self.assertEqual(200, SUMMARY.DEFAULT_FAILURE_GROUP_LIMIT)
        with mock.patch("sys.argv", ["summarize_trx", "--trx-directory", ".", "--output", "unused",
                                     "--source-head", "a" * 40, "--tested-commit", "b" * 40, "--job", "sql-a", "--phase", "test-suite"]):
            self.assertEqual(200, SUMMARY.parse_args().failure_group_limit)
        names = list(SUMMARY.HTTP_STATUS_CODES)
        # Distinct fixed assertion categories supply >50 groups without arbitrary value fields.
        messages = ["Assert." + kind + "() Failure" for kind in sorted(SUMMARY.ASSERTION_KINDS)]
        messages += [self.MESSAGE.replace("Forbidden", name) for name in names if name != "Created"]
        full = self.summarize(messages)
        limited = self.summarize(messages, limit=50)
        self.assertGreater(len(full["failureGroups"]), 50)
        self.assertEqual(0, full["truncatedFailureGroupCount"])
        self.assertEqual(50, len(limited["failureGroups"]))
        self.assertEqual(len(full["failureGroups"]) - 50, limited["truncatedFailureGroupCount"])
        self.assertEqual(full["totals"], limited["totals"])
        with self.assertRaisesRegex(RuntimeError, "between 1 and 200"):
            self.summarize(limit=201)


if __name__ == "__main__":
    unittest.main()
