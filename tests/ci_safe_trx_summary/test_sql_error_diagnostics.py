from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest import mock
from xml.sax.saxutils import escape

SPEC = importlib.util.spec_from_file_location(
    "sql_safe_summary", Path(__file__).resolve().parents[2] / "tools/ci/summarize_trx.py"
)
assert SPEC is not None and SPEC.loader is not None
SUMMARY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SUMMARY)
HEADER = "Microsoft.Data.SqlClient.SqlException (0x80131904)"


class SqlErrorDiagnosticTests(unittest.TestCase):
    def summarize(self, message: str, *, outcome: str = "Failed", raw: bool = False, chunk: int = 17,
                  stdout: str | None = None, output: str | None = None):
        content = message if raw else escape(message)
        if output is None:
            output = '<ErrorInfo><Message>' + content + '</Message></ErrorInfo>'
            if stdout is not None:
                output += '<StdOut>' + escape(stdout) + '</StdOut>'
        source = (
            '<TestRun><Results><UnitTestResult testId="one" outcome="' + outcome + '">'
            '<Output>' + output + '</Output>'
            '</UnitTestResult></Results><TestDefinitions><UnitTest id="one">'
            '<TestMethod className="GoymenERP.Tests.SqlFixture" name="Failure" />'
            '</UnitTest></TestDefinitions></TestRun>'
        )
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "result.trx"
            path.write_text(source, encoding="utf-8")
            with mock.patch.object(SUMMARY, "STREAM_CHUNK_BYTES", chunk):
                result = SUMMARY.build_summary([path], "a" * 40, "b" * 40, "sql-a", "native-failure", 50)
        encoded = json.dumps(result)
        for private in ("DO_NOT_EXPORT", "private-host", "private-table", "private-path", "987654321987654321"):
            self.assertNotIn(private, encoded)
        self.assertEqual(2, result["schemaVersion"])
        self.assertEqual("not_evaluated", result["jobAcceptance"])
        return result

    def summarize_phase_files(self, files):
        with tempfile.TemporaryDirectory() as directory:
            paths = []
            for name, outcome in files:
                path = Path(directory) / name
                path.write_text(
                    '<TestRun><Results><UnitTestResult testId="one" outcome="' + outcome + '">'
                    '</UnitTestResult></Results><TestDefinitions><UnitTest id="one">'
                    '<TestMethod className="GoymenERP.Tests.SqlFixture" name="Failure" />'
                    '</UnitTest></TestDefinitions></TestRun>', encoding="utf-8")
                paths.append(path)
            return SUMMARY.build_summary(paths, "a" * 40, "b" * 40, "sql-a", "sql-regression", 50)

    def test_representative_only_counts_observations_without_phase_acceptance(self):
        result = self.summarize_phase_files([("broad-A.representative.batch-0001.trx", "Failed")])
        phases = result["executionPhaseTotals"]
        self.assertEqual(result["totals"], phases["representative"])
        self.assertEqual({"total": 0, "passed": 0, "failed": 0, "skipped": 0}, phases["fullRegression"])
        self.assertEqual("not_evaluated", result["jobAcceptance"])
        self.assertEqual(1, result["failureGroups"][0]["count"])
        self.assertNotIn("PASS", json.dumps(result))

    def test_mixed_phase_files_keep_all_counts_and_failed_representative(self):
        result = self.summarize_phase_files([
            ("broad-B.representative.batch-0001.trx", "Failed"),
            ("broad-B.batch-0001.trx", "Passed"),
            ("broad-C.batch-0002.trx", "NotExecuted"),
            ("broad-A.representative.batch-00001.trx", "Failed"),
            ("regression-A.representative.batch-0001.trx", "Passed"),
        ])
        self.assertEqual({"total": 5, "passed": 2, "failed": 2, "skipped": 1}, result["totals"])
        phases = result["executionPhaseTotals"]
        self.assertEqual({"total": 1, "passed": 0, "failed": 1, "skipped": 0}, phases["representative"])
        self.assertEqual({"total": 2, "passed": 1, "failed": 0, "skipped": 1}, phases["fullRegression"])
        self.assertEqual({"total": 2, "passed": 1, "failed": 1, "skipped": 0}, phases["other"])
        self.assertEqual(2, result["failureGroups"][0]["count"])
        self.assertEqual("not_evaluated", result["jobAcceptance"])

    def test_nonrepresentative_inputs_preserve_existing_summary_shape(self):
        for name in ("broad-A.batch-0001.trx", "broad-D.representative.batch-0001.trx",
                     "broad-A.representative.batch-0001.trx.extra"):
            with self.subTest(name=name):
                result = self.summarize_phase_files([(name, "Failed")])
                self.assertNotIn("executionPhaseTotals", result)
                self.assertEqual(1, result["totals"]["failed"])

    def test_typed_marker_fills_missing_xunit_provider_number_without_losing_stage(self):
        message = "System.InvalidOperationException : stage\n---- Microsoft.Data.SqlClient.SqlException : DO_NOT_EXPORT"
        result = self.summarize(message, stdout=("CI_SAFE_DIAGNOSTIC:work_delegation_create\n"
                                                "CI_SAFE_SQL_ERROR:sql_error_207"))
        group = result["failureGroups"][0]
        self.assertEqual("sql_error_207", group["sqlErrorCode"])
        self.assertEqual("work_delegation_create", group["diagnosticCode"])
        self.assertEqual("sql_client", group["causeKind"])
        self.assertEqual("not_evaluated", result["jobAcceptance"])
        self.assertEqual("sql_error_208", self.code("CI_SAFE_SQL_ERROR:sql_error_208"))

    def test_typed_marker_projects_only_closed_aliases_and_native_failed_results(self):
        for number in SUMMARY.SQL_ERROR_NUMBERS:
            alias = "sql_error_timeout" if number == "-2" else "sql_error_" + number
            self.assertEqual(alias, self.code("", stdout="CI_SAFE_SQL_ERROR:" + alias))
        for outcome in ("Passed", "NotExecuted", "Skipped", "Error", "Timeout", "Aborted"):
            self.assertIsNone(self.code("", stdout="CI_SAFE_SQL_ERROR:sql_error_208", outcome=outcome))
        for code in ("sql_error_99999", "sql_error_0207", "sql_error_207suffix", "sql_error_207_private_path"):
            self.assertEqual("sql_error_unknown", self.code("", stdout="CI_SAFE_SQL_ERROR:" + code))

    def test_repeated_typed_alias_agrees_but_marker_and_native_record_conflicts_fail_closed(self):
        marker = "CI_SAFE_SQL_ERROR:sql_error_207"
        self.assertEqual("sql_error_207", self.code(marker, stdout=marker + "\n" + marker))
        for stdout in (marker + "\nCI_SAFE_SQL_ERROR:sql_error_208",
                       marker + "\nCI_SAFE_SQL_ERROR:sql_error_unknown",
                       marker + "\nCI_SAFE_SQL_ERROR:sql_error_99999"):
            self.assertEqual("sql_error_unknown", self.code("", stdout=stdout))
        for message in (HEADER + "\nError Number:468,State:0,Class:16",
                        HEADER + "\nError Number:0207,State:0,Class:16",
                        HEADER + "\nError Number:207,State:0,Class:16\nError Number:208,State:0,Class:16"):
            self.assertEqual("sql_error_unknown", self.code(message, stdout=marker))
        self.assertEqual("sql_error_207", self.code(HEADER + "\nError Number:207,State:0,Class:16", stdout=marker))

    def test_typed_marker_rejects_overflow_foreign_children_duplicate_stdout_and_controls(self):
        marker = "CI_SAFE_SQL_ERROR:sql_error_208"
        for output in ("<StdOut>" + marker + "<Foreign>private-host</Foreign></StdOut>",
                       "<StdOut>" + marker + "</StdOut><StdOut>" + marker + "</StdOut>",
                       "<StdOut>" + marker + "\n" + "x" * 16384 + "</StdOut>"):
            result = self.summarize("", output=output)
            self.assertEqual("sql_error_unknown", result["failureGroups"][0]["sqlErrorCode"])
        self.assertEqual("sql_error_unknown", self.code("", stdout=marker + "\u202aprivate-host"))
        result = self.summarize("", output="<Foreign><StdOut>" + marker + "</StdOut></Foreign>")
        self.assertNotIn("sqlErrorCode", result["failureGroups"][0])

    def test_signed_approval_closed_stage_survives_sql_projection(self):
        result = self.summarize("", stdout="CI_SAFE_DIAGNOSTIC:signed_approval_reactivation\nCI_SAFE_SQL_ERROR:sql_error_547")
        self.assertEqual("signed_approval_reactivation", result["failureGroups"][0]["diagnosticCode"])
        self.assertEqual("sql_error_547", result["failureGroups"][0]["sqlErrorCode"])

    def test_selected_failure_stages_are_closed_and_independent_of_sql_marker(self):
        self.assertEqual(71, len(SUMMARY.SELECTED_FAILURE_DIAGNOSTIC_CODES))
        for stage in SUMMARY.SELECTED_FAILURE_DIAGNOSTIC_CODES:
            with self.subTest(stage=stage):
                result = self.summarize("", stdout="CI_SAFE_DIAGNOSTIC:" + stage + "\nCI_SAFE_SQL_ERROR:sql_error_208")
                group = result["failureGroups"][0]
                self.assertEqual(stage, group["diagnosticCode"])
                self.assertEqual("sql_error_208", group["sqlErrorCode"])
        for stage in ("counterparty_identity_legal_name_approve_saved_secret_exception",
                      "inventory_multiple_positions_private", "fiscal_correction_race_third_sql"):
            result = self.summarize("", stdout="CI_SAFE_DIAGNOSTIC:" + stage)
            self.assertNotIn("diagnosticCode", result["failureGroups"][0])

    def test_bank_lock_probe_stages_accept_only_the_thirteen_exact_padded_codes(self):
        for number in range(1, 14):
            stage = f"bank_delegation_lock_probe_{number:02d}"
            for chunk in (1, 17):
                with self.subTest(stage=stage, chunk=chunk):
                    result = self.summarize("", stdout="CI_SAFE_DIAGNOSTIC:" + stage + "\nCI_SAFE_SQL_ERROR:sql_error_1222", chunk=chunk)
                    self.assertEqual(stage, result["failureGroups"][0]["diagnosticCode"])
                    self.assertEqual("sql_error_1222", result["failureGroups"][0]["sqlErrorCode"])
        for suffix in ("00", "14", "99", "1", "9", "001", "013", "014", "13suffix", "13_private_host"):
            result = self.summarize("", stdout="CI_SAFE_DIAGNOSTIC:bank_delegation_lock_probe_" + suffix)
            self.assertNotIn("diagnosticCode", result["failureGroups"][0])
        conflict = "CI_SAFE_DIAGNOSTIC:bank_delegation_lock_probe_01\nCI_SAFE_DIAGNOSTIC:bank_delegation_lock_probe_13"
        self.assertNotIn("diagnosticCode", self.summarize("", stdout=conflict)["failureGroups"][0])
        for outcome in ("Passed", "NotExecuted", "Skipped"):
            self.assertEqual([], self.summarize("", stdout=conflict, outcome=outcome)["failureGroups"])

    def test_canonical_redacted_type_chain_and_actual_owner_frame_reuse_existing_consumer(self):
        relative = "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs"
        stdout = ("System.InvalidOperationException : redacted\n"
                  "---- Microsoft.Data.SqlClient.SqlException : redacted\n"
                  "   at SafeDiagnostic.Frame() in " + relative + ":line 25\n"
                  "CI_SAFE_SQL_ERROR:sql_error_208")
        group = self.summarize("", stdout=stdout)["failureGroups"][0]
        self.assertEqual("invalid_operation", group["exceptionKind"])
        self.assertEqual("sql_client", group["causeKind"])
        self.assertEqual("sql_error_208", group["sqlErrorCode"])
        self.assertEqual(relative, group["sourcePath"])
        self.assertEqual(25, group["sourceLine"])
        self.assertEqual("repository_stdout_frame", group["sourceFrameScope"])
        group = self.summarize("", stdout=stdout.replace(":line 25", ":line 999999"))["failureGroups"][0]
        self.assertNotIn("sourcePath", group)

    def code(self, message: str, **kwargs):
        groups = self.summarize(message, **kwargs)["failureGroups"]
        return groups[0].get("sqlErrorCode") if groups else None

    def test_wrapped_dbupdate_known_provider_record_is_closed_and_chunk_safe(self):
        message = ("Microsoft.EntityFrameworkCore.DbUpdateException: DO_NOT_EXPORT\n ---> " + HEADER
                   + ": private-table private-host C:/private-path\nError Number:468,State:9,Class:16")
        for chunk in (1, 17, 1024 * 1024):
            with self.subTest(chunk=chunk):
                self.assertEqual("sql_error_468", self.code(message, chunk=chunk))

    def test_xunit_formatter_root_and_linear_cause_keep_only_the_reviewed_sql_number(self):
        # The same xUnit 2.9.3 ExceptionUtility.GetMessage format already covered by
        # ClosedAssertionDiagnosticsTests: each child adds exactly four hyphens.
        root = "Microsoft.Data.SqlClient.SqlException : private-table private-host C:/private-path"
        messages = (root, "System.InvalidOperationException : DO_NOT_EXPORT\n---- " + root,
                    "Private.OwnerException : DO_NOT_EXPORT\n---- Microsoft.EntityFrameworkCore.DbUpdateException : private-table\n-------- " + root)
        for message in messages:
            for chunk in (1, 17, 1024 * 1024):
                with self.subTest(message=message.splitlines()[0], chunk=chunk):
                    self.assertEqual("sql_error_547", self.code(message + "\nError Number:547,State:0,Class:16", chunk=chunk))

    def test_xunit_sql_header_cannot_certify_branched_mixed_quoted_or_unknown_leaf_records(self):
        sql = "Microsoft.Data.SqlClient.SqlException : private-table"
        bad = (
            "System.InvalidOperationException : DO_NOT_EXPORT\n---- " + sql + "\n---- System.FormatException : private-table",
            "System.InvalidOperationException : DO_NOT_EXPORT\n---- " + sql + "\n-------- Private.UnknownException : private-table",
            "System.InvalidOperationException : DO_NOT_EXPORT\n-------- " + sql,
            "System.InvalidOperationException : DO_NOT_EXPORT\n ---- " + sql,
            sql + "\nSystem.FormatException : private-table",
            sql + "\n" + sql,
            HEADER + "\n" + sql,
            "DO_NOT_EXPORT\n" + sql,
            "System.InvalidOperationException : DO_NOT_EXPORT\n---- " + sql + "\n-------- " + sql,
            sql + "\n\u202aprivate-table",
        )
        for message in bad:
            with self.subTest(message=message):
                # Noncanonical headers may be omitted; none may publish a known number.
                self.assertIn(self.code(message + "\nError Number:547,State:0,Class:16"), (None, "sql_error_unknown"))
        for number in ("12345", "0547", "987654321987654321"):
            self.assertEqual("sql_error_unknown", self.code(sql + "\nError Number:" + number + ",State:0,Class:16"))
        self.assertEqual("sql_error_unknown", self.code(sql + "\nError Number:547,State:0,Class:16\nError Number:547,State:0,Class:16"))

    def test_all_reviewed_codes_are_fixed_categories(self):
        for number in SUMMARY.SQL_ERROR_NUMBERS:
            with self.subTest(number=number):
                expected = "sql_error_timeout" if number == "-2" else "sql_error_" + number
                self.assertEqual(expected, self.code(HEADER + "\nError Number:" + number + ",State:0,Class:16"))

    def test_native_delegation_lock_timeout_keeps_only_the_reviewed_1222_category(self):
        message = (HEADER + ": DO_NOT_EXPORT private-table private-host C:/private-path"
                   + " actor=987654321987654321 SELECT * FROM private-table\nError Number:1222,State:51,Class:16")
        for chunk in (1, 17, 1024):
            self.assertEqual("sql_error_1222", self.code(message, chunk=chunk))
        for number in ("01222", "12220", "12221"):
            self.assertEqual("sql_error_unknown", self.code(HEADER + "\nError Number:" + number + ",State:0,Class:16"))

    def test_unknown_malformed_overflow_and_conflicting_records_cannot_export_numbers(self):
        records = (
            "Error Number:987654321987654321,State:0,Class:16",
            "Error Number:12345,State:0,Class:16", "Error Number:0468,State:0,Class:16",
            "Error Number:468,State:256,Class:16", "Error Number:468,State:0,Class:999",
            "Error Number:468,State:0,Class:16\nError Number:207,State:0,Class:16",
            "Error Number:468,State:0,Class:16\nError Number:468,State:0,Class:16",
            "Error Number:468,State:0,Class:16 trailing-private-path",
        )
        for record in records:
            with self.subTest(record=record):
                self.assertEqual("sql_error_unknown", self.code(HEADER + "\n" + record))
        self.assertEqual("sql_error_unknown", self.code(HEADER + "\n" + HEADER + "\nError Number:468,State:0,Class:16"))

    def test_number_without_exact_provider_header_is_ignored(self):
        for header in ("", "System.Data.SqlClient.SqlException (0x80131904)", "Microsoft.Data.SqlClient.SqlException (0xDEADBEEF)"):
            self.assertIsNone(self.code(header + "\nError Number:468,State:0,Class:16"))

    def test_oversized_message_never_certifies_truncated_record(self):
        for message in (HEADER + "\nError Number:468,State:0,Class:16\n" + "x" * 16384,
                        "x" * 16384 + HEADER + "\nError Number:468,State:0,Class:16"):
            self.assertIsNone(self.code(message))

    def test_passed_and_skipped_messages_do_not_produce_failure_diagnostics(self):
        for outcome in ("Passed", "NotExecuted", "Skipped"):
            result = self.summarize(HEADER + "\nError Number:468,State:0,Class:16", outcome=outcome)
            self.assertEqual([], result["failureGroups"])
            self.assertEqual(0, result["totals"]["failed"])

    def test_nested_foreign_error_info_and_message_children_are_ignored(self):
        payload = escape(HEADER + "\nError Number:468,State:0,Class:16")
        for message in ("<Foreign><ErrorInfo><Message>" + payload + "</Message></ErrorInfo></Foreign>",
                        "<Foreign>" + payload + "</Foreign>"):
            self.assertIsNone(self.code(message, raw=True))

    def test_existing_marker_and_sql_projection_coexist_without_changing_counts(self):
        message = "CI_SAFE_DIAGNOSTIC:mfg_customer_arrange\n" + HEADER + "\nError Number:207,State:0,Class:16"
        result = self.summarize(message)
        self.assertEqual({"total": 1, "passed": 0, "failed": 1, "skipped": 0}, result["totals"])
        self.assertEqual("mfg_customer_arrange", result["failureGroups"][0]["diagnosticCode"])
        self.assertEqual("sql_error_207", result["failureGroups"][0]["sqlErrorCode"])

    def test_failed_native_stdout_projects_only_closed_exception_sql_and_tracked_frame(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/SqlServerTestDatabase.cs"
        stdout = ("fail: DO_NOT_EXPORT private-host private-table\n  " + HEADER
                  + ": DO_NOT_EXPORT 987654321987654321\nError Number:468,State:9,Class:16\n"
                  + " at Private.Owner() in C:/private-path/checkout/" + relative + ":line 1")
        for chunk in (1, 17, 1024 * 1024):
            with self.subTest(chunk=chunk):
                result = self.summarize("Assert.True() Failure", stdout=stdout, chunk=chunk)
                group = result["failureGroups"][0]
                self.assertEqual("sql_client", group["exceptionKind"])
                self.assertEqual("sql_error_468", group["sqlErrorCode"])
                self.assertEqual(relative, group["sourcePath"])
                self.assertEqual(1, group["sourceLine"])
                self.assertEqual("repository_stdout_frame", group["sourceFrameScope"])
                self.assertNotIn("Private.Owner", json.dumps(result))
                self.assertEqual({"total": 1, "passed": 0, "failed": 1, "skipped": 0}, result["totals"])

    def test_stdout_preserves_error_info_primary_exception_and_marks_sql_conflict_unknown(self):
        message = "System.InvalidOperationException: DO_NOT_EXPORT"
        stdout = HEADER + ": private-table\nError Number:468,State:0,Class:16"
        group = self.summarize(message, stdout=stdout)["failureGroups"][0]
        self.assertEqual("invalid_operation", group["exceptionKind"])
        self.assertEqual("sql_error_468", group["sqlErrorCode"])
        message = HEADER + ": private-table\nError Number:547,State:0,Class:16"
        self.assertEqual("sql_error_unknown", self.summarize(message, stdout=stdout)["failureGroups"][0]["sqlErrorCode"])

    def test_failed_stdout_exception_fallback_rejects_duplicate_nested_overflow_control_and_multiple_roots(self):
        native = escape(HEADER + ": private-table\nError Number:468,State:0,Class:16")
        outputs = (
            '<StdOut>' + native + '</StdOut><StdOut>' + native + '</StdOut>',
            '<Foreign><StdOut>' + native + '</StdOut></Foreign>',
            '<StdOut><Foreign>' + native + '</Foreign></StdOut>',
            '<StdOut>' + native + 'x' * 16384 + '</StdOut>',
            '<StdOut>' + native + '\u202a</StdOut>',
            '<StdOut>' + native + '\nSystem.TimeoutException: private-host</StdOut>',
            '<StdOut>System.InvalidOperationException: DO_NOT_EXPORT\nquoted ' + native + '</StdOut>',
        )
        for output in outputs:
            with self.subTest(output=output[:35]):
                group = self.summarize("", output=output)["failureGroups"][0]
                self.assertFalse(set(group) & {"exceptionKind", "causeKind", "sqlErrorCode", "sourcePath", "sourceLine"})

    def test_stdout_fallback_never_projects_passed_or_skipped_output_and_untracked_paths(self):
        stdout = HEADER + ": private-table\nError Number:547,State:0,Class:16"
        for outcome in ("Passed", "NotExecuted", "Skipped"):
            self.assertEqual([], self.summarize("", stdout=stdout, outcome=outcome)["failureGroups"])
        for outcome in ("Error", "Timeout", "Aborted", "Unknown"):
            group = self.summarize("", stdout=stdout, outcome=outcome)["failureGroups"][0]
            self.assertFalse(set(group) & {"exceptionKind", "causeKind", "sqlErrorCode", "sourcePath"})
        group = self.summarize("", stdout=stdout + "\n at Private.Owner() in C:/private-path/tests/Untracked.cs:line 1")["failureGroups"][0]
        self.assertNotIn("sourcePath", group)
        self.assertNotIn("Private.Owner", json.dumps(group))

    def test_stdout_unknown_sql_number_and_linear_public_cause_remain_closed(self):
        stdout = ("System.InvalidOperationException : DO_NOT_EXPORT\n"
                  "---- Microsoft.Data.SqlClient.SqlException : private-table\n"
                  "Error Number:987654321987654321,State:0,Class:16")
        group = self.summarize("", stdout=stdout)["failureGroups"][0]
        self.assertEqual("invalid_operation", group["exceptionKind"])
        self.assertEqual("sql_client", group["causeKind"])
        self.assertEqual("sql_error_unknown", group["sqlErrorCode"])

    def test_error_info_source_frame_precedes_stdout_and_stdout_cannot_prove_http_pair(self):
        relative = "tests/GoymenERP.Api.IntegrationTests/SqlServerTestDatabase.cs"
        frame = " at Private.Owner() in C:/private-path/" + relative + ":line "
        message = "System.InvalidOperationException: DO_NOT_EXPORT\n" + frame + "2"
        stdout = HEADER + ": private-table\n" + frame + "1"
        group = self.summarize(message, stdout=stdout)["failureGroups"][0]
        self.assertEqual(2, group["sourceLine"])
        self.assertEqual("repository_message_frame", group["sourceFrameScope"])
        message = "Assert.Equal() Failure: Values differ\nExpected: Created\nActual:   InternalServerError"
        with mock.patch.object(SUMMARY.RepositorySourceResolver, "http_expected_at", return_value="Created") as lookup:
            group = self.summarize(message, stdout=stdout)["failureGroups"][0]
        lookup.assert_not_called()
        self.assertNotIn("httpExpectedStatus", group)

    def http_failure_output(self, stdout: str, *, raw_stdout: bool = False):
        relative = "tests/GoymenERP.Api.IntegrationTests/ManufacturingApiSqlServerRelationalAcceptanceTests.cs"
        source = SUMMARY.REPOSITORY_ROOT.joinpath(relative).read_text(encoding="utf-8")
        line = source.splitlines().index("            Assert.Equal(HttpStatusCode.Created, response.StatusCode);") + 1
        message = "Assert.Equal() Failure: Values differ\nExpected: Created\nActual:   InternalServerError"
        stack = " at Private.RequireCreated() in C:/private-path/" + relative + ":line " + str(line)
        output = "<ErrorInfo><Message>" + escape(message) + "</Message><StackTrace>" + escape(stack) + "</StackTrace></ErrorInfo>"
        output += stdout if raw_stdout else "<StdOut>" + escape(stdout) + "</StdOut>"
        return output, relative, line

    def summarize_http_output(self, output: str, primary: str, line: int, *, chunk: int = 17):
        # Static C# assertion recognition has separate tests. Pin its decision here so these
        # cases isolate frame precedence while retaining real tracked-path/line validation.
        with mock.patch.object(SUMMARY.RepositorySourceResolver, "http_expected_at", return_value="Created") as lookup:
            result = self.summarize("", output=output, chunk=chunk)
        lookup.assert_called_once_with(primary, line)
        return result

    def test_secondary_stdout_frame_keeps_primary_http_helper_and_observed_backend_location(self):
        relative = "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs"
        stdout = ("System.InvalidOperationException : redacted\n"
                  "   at SafeDiagnostic.Frame() in " + relative + ":line 25\n"
                  "CI_SAFE_SQL_ERROR:sql_error_208")
        output, primary, line = self.http_failure_output(stdout)
        for chunk in (1, 17, 1024 * 1024):
            with self.subTest(chunk=chunk):
                result = self.summarize_http_output(output, primary, line, chunk=chunk)
                group = result["failureGroups"][0]
                self.assertEqual((primary, line, "repository_source"),
                                 (group["sourcePath"], group["sourceLine"], group["sourceFrameScope"]))
                self.assertEqual((201, 500), (group["httpExpectedStatus"], group["httpActualStatus"]))
                self.assertEqual((relative, 25, "repository_stdout_frame"),
                                 (group["stdoutSourcePath"], group["stdoutSourceLine"], group["stdoutSourceFrameScope"]))
                self.assertEqual("sql_error_208", group["sqlErrorCode"])
                self.assertEqual({"total": 1, "passed": 0, "failed": 1, "skipped": 0}, result["totals"])

    def test_rejected_secondary_stdout_never_discards_primary_http_evidence(self):
        relative = "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs"
        header = "System.InvalidOperationException : redacted\n"
        frame = "   at SafeDiagnostic.Frame() in " + relative + ":line 25"
        good = header + frame
        cases = (header + frame.replace(":line 25", ":line 999999"),
                 header + frame.replace(relative, "tests/NotTrackedPrivate.cs"),
                 header + frame.replace(relative, "../" + relative),
                 good + "\nSystem.ArgumentException : redacted",
                 good + "\n" + "x" * 16384,
                 good + "\u202aprivate-host")
        for stdout in cases:
            output, primary, line = self.http_failure_output(stdout)
            group = self.summarize_http_output(output, primary, line)["failureGroups"][0]
            self.assertEqual((primary, line), (group["sourcePath"], group["sourceLine"]))
            self.assertEqual((201, 500), (group["httpExpectedStatus"], group["httpActualStatus"]))
            self.assertFalse(any(key.startswith("stdoutSource") for key in group))
        for stdout in ("<StdOut>" + escape(good) + "<Foreign>private-host</Foreign></StdOut>",
                       "<StdOut>" + escape(good) + "</StdOut><StdOut>" + escape(good) + "</StdOut>"):
            output, primary, line = self.http_failure_output(stdout, raw_stdout=True)
            group = self.summarize_http_output(output, primary, line)["failureGroups"][0]
            self.assertEqual((primary, line), (group["sourcePath"], group["sourceLine"]))
            self.assertEqual((201, 500), (group["httpExpectedStatus"], group["httpActualStatus"]))
            self.assertFalse(any(key.startswith("stdoutSource") for key in group))

    def test_secondary_locations_remain_distinct_observed_failure_groups(self):
        relative = "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs"
        results = []
        for line in (25, 26):
            stdout = "System.InvalidOperationException : redacted\n   at SafeDiagnostic.Frame() in " + relative + ":line " + str(line)
            output, _, _ = self.http_failure_output(stdout)
            results.append('<UnitTestResult testId="one" outcome="Failed"><Output>' + output + '</Output></UnitTestResult>')
        source = ('<TestRun><Results>' + ''.join(results) + '</Results><TestDefinitions><UnitTest id="one">'
                  '<TestMethod className="GoymenERP.Tests.SqlFixture" name="Failure" />'
                  '</UnitTest></TestDefinitions></TestRun>')
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "result.trx"
            path.write_text(source, encoding="utf-8")
            result = SUMMARY.build_summary([path], "a" * 40, "b" * 40, "sql-a", "native-failure", 50)
        self.assertEqual(2, result["totals"]["failed"])
        self.assertEqual([25, 26], [group["stdoutSourceLine"] for group in result["failureGroups"]])
        self.assertEqual([1, 1], [group["count"] for group in result["failureGroups"]])


if __name__ == "__main__":
    unittest.main()
