#!/usr/bin/env python3
"""Summarize observed VSTest TRX results, without certifying job completeness."""

from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path
import re
import sys
import subprocess
import time
from xml.parsers import expat


MAX_TRX_FILES = 128
MAX_TRX_BYTES = 256 * 1024 * 1024
MAX_TOTAL_TRX_BYTES = 512 * 1024 * 1024
MAX_TEST_DEFINITIONS = 2_000_000
MAX_TEST_RESULTS = 2_000_000
MAX_METADATA_CHARS = 4096
MAX_XML_DEPTH = 256
MAX_DIAGNOSTIC_SCAN_CHARS = 16 * 1024
MAX_DIAGNOSTIC_CODE_CHARS = 96
STREAM_CHUNK_BYTES = 1024 * 1024
DEFAULT_FAILURE_GROUP_LIMIT = 200
HEAD_PATTERN = re.compile(r"^[0-9a-fA-F]{40}$")
LABEL_PATTERN = re.compile(r"^[a-z0-9][a-z0-9._-]{0,63}$")
CLASS_PATTERN = re.compile(r"^[A-Za-z_][A-Za-z0-9_.+`]*$")
METHOD_PATTERN = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$")

PASSED_OUTCOMES = {"passed"}
SKIPPED_OUTCOMES = {"notexecuted", "inconclusive", "skipped"}
FAILURE_CATEGORIES = {
    "failed": "assertion_or_test_failure",
    "error": "test_error",
    "timeout": "timeout",
    "aborted": "aborted",
}
DIAGNOSTIC_MARKER_PREFIX = "CI_SAFE_DIAGNOSTIC:"
FINANCE_WORK_LEGACY_TEST_FQN = (
    "GoymenERP.Api.IntegrationTests."
    "FinanceOfficialInvoiceImportWorkDeliverySqlServerRelationalAcceptanceTests."
    "Legacy_previous_migration_receipt_replays_after_up_without_fabricating_work_history"
)
FINANCE_WORK_LEGACY_DIAGNOSTIC_CODES = frozenset(
    {
        "finance_work_legacy_start",
        "finance_work_legacy_seed",
        "finance_work_legacy_up",
        "finance_work_legacy_replay",
        "finance_work_legacy_counts",
        "finance_work_legacy_down_up",
        "finance_work_legacy_preview_validation",
        "finance_work_legacy_serialization",
        "finance_work_legacy_batch_insert",
        "finance_work_legacy_command_insert",
    }
)
SELECTED_FAILURE_DIAGNOSTIC_CODES = frozenset(
    {f"counterparty_identity_legal_name_approve_{stage}_{fault}_{outcome}"
     for stage in ("pending_audit", "saved")
     for fault in ("permission", "actor", "company", "delegation")
     for outcome in ("exception", "returned")}
    | {f"bank_delegation_{stage}" for stage in (
        "startup", "bank_pending", "iban_pending", "bank_proof", "iban_proof", "bank_first",
        "iban_first", "bank_replay", "iban_replay", "bank_effect", "iban_effect", "money_effect")}
    | {f"bank_delegation_lock_probe_{number:02d}" for number in range(1, 14)}
    | {f"inventory_multiple_positions_{stage}" for stage in ("arrange", "accept", "return", "allocation", "scrap")}
    | {f"fiscal_correction_race_{first}_{second}"
       for first in ("success", "accounting", "sql", "invalid_operation", "other")
       for second in ("success", "accounting", "sql", "invalid_operation", "other")}
)
NATIVE_DELEGATION_DIAGNOSTIC_CODES = frozenset(
    {"native_delegation_seed", "native_delegation_work_migrate"}
    | {f"native_delegation_lock_probe_{number}" for number in range(1, 14)}
)
DIAGNOSTIC_CODES = frozenset(
    {
        "product_price_list_startup_ef_db_update",
        "product_price_list_startup_http_failure",
        "product_price_list_startup_invalid_operation",
        "product_price_list_startup_sql_208",
        "product_price_list_startup_sql_547",
        "product_price_list_startup_sql_1776",
        "product_price_list_startup_sql_2601",
        "product_price_list_startup_sql_2627",
        "product_price_list_startup_sql_2714",
        "product_price_list_startup_unknown",
        "finance_command_startup_health",
        "finance_command_startup_migrate",
        "finance_command_startup_document_numbers",
        "mfg_customer_arrange",
        "mfg_customer_issue",
        "mfg_customer_return",
        "mfg_customer_output",
        "mfg_customer_replay",
        "mfg_customer_assert",
        "inventory_return_stock_arrange",
        "inventory_return_stock_stage",
        "inventory_return_stock_replay",
        "signed_approval_reactivation",
        "work_delegation_arrange",
        "work_delegation_create",
        "work_delegation_revoke",
        "acc_nj_sql_receipt_record_replay",
        "acc_nj_sql_startup_bankseed",
        "acc_nj_sql_receipt_prepare",
        "acc_nj_sql_receipt_record",
        "acc_nj_sql_receipt_replay_freshread_counts",
        "acc_nj_sql_catalog_prepare_activate",
        "acc_nj_sql_journal_create_replay_approve",
        "acc_nj_sql_trial_balance",
        "acc_normal_draft_startup",
        "acc_normal_draft_create",
        "acc_normal_draft_restore",
        "acc_normal_draft_approve",
        "acc_normal_draft_reopen",
        "acc_normal_draft_late_fence",
        "acc_normal_draft_race",
        "fin_import_pending_startup",
        "fin_import_pending_arrange",
        "fin_import_pending_list",
        "fin_import_pending_detail",
        "fin_import_pending_isolation",
        "fin_import_pending_approval",
        "acc_catalog_down_setup",
        "acc_catalog_down_refusal",
        "acc_catalog_down_empty_down_up",
        "product_technical_release_rollback_setup",
        "product_technical_release_rollback_footprint",
        "product_technical_release_rollback_card_reference",
        "product_technical_release_rollback_replay_reference",
        "product_technical_release_rollback_replay_prerequisite",
        "product_technical_release_rollback_replay_terminal_insert",
        "product_technical_release_rollback_replay_refusal",
        "product_technical_release_rollback_lifetime",
        "product_technical_release_rollback_unreferenced",
        "product_technical_release_rollback_reapply",
    }
).union(FINANCE_WORK_LEGACY_DIAGNOSTIC_CODES, NATIVE_DELEGATION_DIAGNOSTIC_CODES, SELECTED_FAILURE_DIAGNOSTIC_CODES)
# TRX files cannot establish discovery equivalence, verifier success, or whether
# subsequent batches ran. These additive fields deliberately never certify a job.
TRX_EVIDENCE_SCOPE = {
    "evidenceScope": "observed_trx_results_only",
    "groupCompleteness": "unknown",
    "jobAcceptance": "not_evaluated",
}
# This is a closed numeric projection, never a SQL message or a root-cause claim.
SQL_PROVIDER_HEADER = "Microsoft.Data.SqlClient.SqlException (0x80131904)"
SQL_XUNIT_PROVIDER_HEADER = re.compile(r"(?m)^(?:(?:----)+ )?Microsoft\.Data\.SqlClient\.SqlException : ")

SQL_ERROR_NUMBERS = frozenset({"156", "468", "207", "208", "547", "2601", "2627", "2714", "1776", "1205", "1222", "-2", "4060", "18456"})
SQL_ERROR_RECORD = re.compile(
    r"(?m)^Error Number:(-?(?:0|[1-9][0-9]{0,9})),State:(0|[1-9][0-9]{0,2}),Class:(0|[1-9][0-9]{0,2})[ \t]*\r?$"
)
ASSERTION_KINDS = frozenset({
    "Equal", "NotEqual", "Single", "Empty", "NotEmpty", "Contains", "DoesNotContain",
    "Throws", "ThrowsAny", "True", "False", "Null", "NotNull", "Same", "NotSame",
    "IsType", "IsNotType", "IsAssignableFrom", "Collection", "All", "InRange",
    "NotInRange", "Equivalent", "Fail", "Multiple", "StartsWith", "EndsWith",
    "Matches", "DoesNotMatch", "StrictEqual", "NotStrictEqual",
})
ASSERTION_HEADER = re.compile(r"(?m)^Assert\.([A-Za-z]+)\(\) Failure(?=:|$)")
EXCEPTION_KINDS = {
    "GoymenERP.Api.WorkRuntime.WorkDecisionException": "work_decision",
    "System.InvalidOperationException": "invalid_operation",
    "System.ArgumentException": "argument",
    "System.ArgumentNullException": "argument_null",
    "System.ArgumentOutOfRangeException": "argument_out_of_range",
    "System.NullReferenceException": "null_reference",
    "System.ObjectDisposedException": "object_disposed",
    "System.TimeoutException": "timeout",
    "System.IO.IOException": "io",
    "System.IO.InvalidDataException": "invalid_data",
    "System.FormatException": "format",
    "System.OverflowException": "overflow",
    "System.NotSupportedException": "not_supported",
    "System.UnauthorizedAccessException": "unauthorized_access",
    "System.OperationCanceledException": "operation_canceled",
    "System.Threading.Tasks.TaskCanceledException": "task_canceled",
    "System.Collections.Generic.KeyNotFoundException": "key_not_found",
    "Microsoft.EntityFrameworkCore.DbUpdateException": "ef_db_update",
    "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException": "ef_db_update_concurrency",
    "Microsoft.Data.SqlClient.SqlException": "sql_client",
    "Xunit.Sdk.XunitException": "xunit_assertion",
    **{"Xunit.Sdk." + kind + "Exception": "xunit_" + kind.lower() for kind in ASSERTION_KINDS},
}
EXCEPTION_HEADER = re.compile(
    r"^(?:---> )?([A-Za-z_][A-Za-z0-9_.+`]{0,255}Exception)(?: \(0x[0-9A-Fa-f]{8}\))?[ \t]*:"
)
XUNIT_CAUSE_HEADER = re.compile(r"^([A-Za-z_][A-Za-z0-9_.+`]{0,255}) : ")
MAX_CAUSE_CHAIN_LENGTH = 8
HTTP_STATUS_CODES = {
    "Continue": 100, "SwitchingProtocols": 101,
    "OK": 200, "Created": 201, "Accepted": 202, "NonAuthoritativeInformation": 203,
    "NoContent": 204, "ResetContent": 205, "PartialContent": 206,
    "MultipleChoices": 300, "MovedPermanently": 301, "Found": 302, "SeeOther": 303,
    "NotModified": 304, "UseProxy": 305, "TemporaryRedirect": 307, "PermanentRedirect": 308,
    "BadRequest": 400, "Unauthorized": 401, "PaymentRequired": 402, "Forbidden": 403,
    "NotFound": 404, "MethodNotAllowed": 405, "NotAcceptable": 406,
    "ProxyAuthenticationRequired": 407, "RequestTimeout": 408, "Conflict": 409,
    "Gone": 410, "LengthRequired": 411, "PreconditionFailed": 412,
    "RequestEntityTooLarge": 413, "RequestUriTooLong": 414, "UnsupportedMediaType": 415,
    "RequestedRangeNotSatisfiable": 416, "ExpectationFailed": 417,
    "UnprocessableEntity": 422, "UpgradeRequired": 426, "TooManyRequests": 429,
    "InternalServerError": 500, "NotImplemented": 501, "BadGateway": 502,
    "ServiceUnavailable": 503, "GatewayTimeout": 504, "HttpVersionNotSupported": 505,
}
HTTP_EQUAL_MESSAGE = re.compile(
    r"\AAssert\.Equal\(\) Failure: Values differ\r?\n"
    r"Expected: ([A-Za-z]+)\r?\nActual:   ([A-Za-z]+)(?:\r?\n)?\Z"
)
MAX_HTTP_SOURCE_LOOKUPS = 256
MAX_HTTP_SOURCE_LINES = 4
CSHARP_LITERAL_OPENING = re.compile(r'(?:\$@|@\$|@|\$)?"|\x27')
FailureKey = tuple[str | None, str, str | None, str | None, str | None, int | None, str | None, str | None, str | None, str | None, int | None, int | None, str | None, int | None, str | None]


def closed_http_status_names(message: str) -> tuple[str, str] | None:
    match = HTTP_EQUAL_MESSAGE.fullmatch(message)
    if match is None:
        return None
    expected, actual = match.groups()
    if expected not in HTTP_STATUS_CODES or actual not in HTTP_STATUS_CODES:
        return None
    if HTTP_STATUS_CODES[expected] == HTTP_STATUS_CODES[actual]:
        return None
    return expected, actual


def csharp_code_mask(source: str) -> str | None:
    """Keep code positions, masking comments/literals; incomplete or exotic literals deny proof.

    This is only a conservative source check, not a C# parser. Interpolated raw strings
    and preprocessor directives are deliberately unsupported rather than guessed.
    """
    masked = list(source)

    def blank(start: int, end: int) -> None:
        for index in range(start, end):
            if source[index] not in "\r\n":
                masked[index] = " "

    def literal(start: int, depth: int = 0) -> int | None:
        if depth > 8:
            return None
        prefix = CSHARP_LITERAL_OPENING.match(source, start)
        if prefix is None:
            return None
        opening = prefix.group()
        quote = opening[-1]
        cursor = start + len(opening)
        verbatim = "@" in opening
        interpolated = "$" in opening
        if quote == '"' and source.startswith('"""', cursor - 1):
            if interpolated or verbatim:
                return None
            count = len(re.match(r'"+', source[cursor - 1:]).group())
            end = source.find('"' * count, cursor - 1 + count)
            return None if end < 0 else end + count
        while cursor < len(source):
            char = source[cursor]
            if char == quote:
                if verbatim and source.startswith('""', cursor):
                    cursor += 2
                    continue
                return cursor + 1
            if char == "\\" and not verbatim:
                cursor += 2
                continue
            if char in "\r\n" and not verbatim:
                return None
            if interpolated and char == "{":
                if source.startswith("{{", cursor):
                    cursor += 2
                    continue
                braces = 1
                cursor += 1
                while cursor < len(source) and braces:
                    if source.startswith("//", cursor) or source.startswith("/*", cursor):
                        return None
                    if CSHARP_LITERAL_OPENING.match(source, cursor):
                        cursor = literal(cursor, depth + 1)
                        if cursor is None:
                            return None
                        continue
                    braces += (source[cursor] == "{") - (source[cursor] == "}")
                    cursor += 1
                if braces:
                    return None
                continue
            cursor += 1
        return None

    cursor = 0
    while cursor < len(source):
        start = cursor
        if source.startswith("//", cursor):
            end = source.find("\n", cursor)
            cursor = len(source) if end < 0 else end
        elif source.startswith("/*", cursor):
            end = source.find("*/", cursor + 2)
            if end < 0:
                return None
            cursor = end + 2
        elif CSHARP_LITERAL_OPENING.match(source, cursor):
            cursor = literal(cursor)
            if cursor is None:
                return None
        else:
            # A conditional compilation region cannot establish an actual assertion.
            if source[cursor] == "#":
                return None
            cursor += 1
            continue
        blank(start, cursor)
    return "".join(masked)


def static_http_expected(code: str) -> str | None:
    candidates = list(re.finditer(r"(?<![A-Za-z0-9_.])Assert\s*\.\s*Equal\s*\(", code))
    if len(candidates) != 1 or not re.fullmatch(r"[ \t]*", code[:candidates[0].start()]):
        return None
    begin = candidates[0].end()
    depth = 0
    commas: list[int] = []
    for index in range(begin, len(code)):
        char = code[index]
        if char == ")" and depth == 0:
            if len(commas) != 1 or not re.match(r"\s*;", code[index + 1:]):
                return None
            expected = re.fullmatch(r"\s*HttpStatusCode\.([A-Za-z]+)\s*", code[begin:commas[0]])
            actual = code[commas[0] + 1:index].strip()
            if expected is None or expected[1] not in HTTP_STATUS_CODES or not re.fullmatch(r"[\s\S]+\.StatusCode", actual):
                return None
            return expected[1]
        if char in "([{":
            depth += 1
        elif char in ")]}":
            depth -= 1
            if depth < 0:
                return None
        elif char == "," and depth == 0:
            commas.append(index)
        elif char == ";" and depth == 0:
            return None
    return None


def closed_cause_kind(message: str) -> str | None:
    """Closed alias for the last header of one bounded, linear exception chain.

    xUnit 2.9.3 ExceptionUtility.GetMessage uses four hyphens per child level:
    https://github.com/xunit/xunit/blob/v2-2.9.3/src/common/ExceptionUtility.cs
    Untrusted messages cannot establish a root cause; branches, unknown leaves,
    malformed headers, mixed formats and excess depth never select a known alias.
    """
    lines = message.split("\n")
    first_index = next((i for i, line in enumerate(lines) if line.strip()), None)
    if first_index is None or EXCEPTION_HEADER.match(lines[first_index].strip()) is None:
        return None
    candidates = [line.removesuffix("\r") for line in lines[first_index + 1:]
                  if line.lstrip(" \t").startswith(("----", "--->"))]
    if not candidates:
        return None
    if any((ord(char) < 32 and char not in "\r\n\t") or 127 <= ord(char) <= 159
           or char in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for char in message):
        return "unknown"
    root = XUNIT_CAUSE_HEADER.match(lines[first_index].strip())
    if root is None:
        return "unknown"
    seen = {root[1]}
    kind = None
    depth = 0
    for line in lines[first_index + 1:]:
        line = line.removesuffix("\r")
        stripped = line.lstrip(" \t")
        if stripped.startswith(("----", "--->")):
            match = re.match(r"^(----)+ ", line)
            if match is None or len(match[0][:-1]) != 4 * (depth + 1):
                return "unknown"
            header_text = line[len(match[0]):]
            header = XUNIT_CAUSE_HEADER.match(header_text)
            if header is None or header[1] in seen:
                return "unknown"
            seen.add(header[1])
            depth += 1
            if depth >= MAX_CAUSE_CHAIN_LENGTH:
                return "unknown"
            kind = EXCEPTION_KINDS.get(header[1], "unknown")
        elif XUNIT_CAUSE_HEADER.match(stripped) is not None or EXCEPTION_HEADER.match(stripped) is not None:
            # A second root/quoted unprefixed header is not a child.
            return "unknown"
    return kind


def closed_exception_kind(message: str) -> str | None:
    first = next((line.strip() for line in message.splitlines() if line.strip()), "")
    header = EXCEPTION_HEADER.match(first)
    return EXCEPTION_KINDS.get(header[1], "unknown") if header is not None else None


def closed_stdout_exception_block(stdout: str) -> str | None:
    """One bounded native exception block, never arbitrary log text or multiple failures.

    A logger may precede/indent the exception. Only its closed aliases, provider
    number and tracked source frame can be projected; its text is never emitted.
    """
    if any((ord(char) < 32 and char not in "\r\n\t") or 127 <= ord(char) <= 159
           or char in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for char in stdout):
        return None
    lines = stdout.splitlines()
    roots = [index for index, line in enumerate(lines)
             if not line.lstrip().startswith(("--->", "----"))
             and EXCEPTION_HEADER.match(line.lstrip()) is not None]
    if len(roots) != 1:
        return None
    block = "\n".join([lines[roots[0]].lstrip(), *lines[roots[0] + 1:]])
    if SQL_PROVIDER_HEADER in block and re.search(
        r"(?m)^[ \t]*(?:---> )?" + re.escape(SQL_PROVIDER_HEADER) + r"(?:[ \t]*:|[ \t]*$)", block
    ) is None:
        return None  # A provider name quoted inside log/message text is not a header.
    return block


def closed_assertion_kind(message: str) -> str | None:
    if not re.search(r"(?m)^Assert\.", message):
        return None
    candidates = ASSERTION_HEADER.findall(message)
    if len(candidates) != 1 or candidates[0] not in ASSERTION_KINDS:
        return "unknown"
    return candidates[0]


def matching_source_frame(stack: str, test_fqn: str | None) -> tuple[int | None, str | None]:
    """Project untrusted TRX line metadata, never a path or unverified helper name."""
    if test_fqn is None:
        return None, None
    frame_tail = r"\([^()\r\n]*\) in [^\r\n]+:line ([1-9][0-9]{0,5})[ \t]*\r?$"
    exact_prefix = r"(?m)^[ \t]*at " + re.escape(test_fqn)
    exact_count = len(re.findall(exact_prefix + r"\(", stack))
    if exact_count:
        candidates = re.findall(exact_prefix + frame_tail, stack)
        if exact_count == 1 and len(candidates) == 1:
            return int(candidates[0]), "exact_test_method"
        return None, None
    class_name, _ = test_fqn.rsplit(".", 1)
    helper_prefix = r"(?m)^[ \t]*at " + re.escape(class_name) + r"\."
    # Count even malformed/noncanonical same-class frames before considering one.
    class_count = len(re.findall(helper_prefix, stack))
    candidates = re.findall(helper_prefix + r"([A-Za-z_][A-Za-z0-9_]*)" + frame_tail, stack)
    if (
        1 <= class_count <= 8
        and len(candidates) == class_count
        and len(set(candidates)) == len(candidates)
    ):
        # Stack order localizes the nearest frame; this is not source validation.
        return int(candidates[0][1]), "same_test_class_helper"
    return None, None


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
MAX_SOURCE_FILE_BYTES = 4 * 1024 * 1024
MAX_SOURCE_PATH_LOOKUPS = 128
MAX_REPOSITORY_FRAMES = 8
SOURCE_PATH_PATTERN = re.compile(r"^(?:src/backend|tests)/[A-Za-z0-9_./-]+\.cs$")
REPOSITORY_FRAME = re.compile(
    r"(?m)^[ \t]*at [^\r\n]+? in ([^\r\n]+\.cs):line ([1-9][0-9]{0,5})[ \t]*\r?$"
)


class RepositorySourceResolver:
    """Validate public tracked paths; projected locations remain untrusted TRX metadata."""

    def __init__(self) -> None:
        self.root = REPOSITORY_ROOT.resolve()
        self.line_counts: dict[str, int | None] = {}
        self.http_expected: dict[tuple[str, int], str | None] = {}
        self.lookup_seconds = 0.0

    def _line_count(self, relative: str) -> int | None:
        if relative in self.line_counts:
            return self.line_counts[relative]
        if len(self.line_counts) >= MAX_SOURCE_PATH_LOOKUPS or self.lookup_seconds >= 5.0:
            return None
        self.line_counts[relative] = None
        started = time.monotonic()
        try:
            candidate = self.root / relative
            resolved = candidate.resolve(strict=True)
            if not resolved.is_relative_to(self.root) or not resolved.is_file():
                return None
            before = resolved.stat()
            if before.st_size > MAX_SOURCE_FILE_BYTES:
                return None
            membership = subprocess.run(
                ["git", "ls-files", "--error-unmatch", "--", ":(top,literal)" + relative],
                cwd=self.root, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                timeout=max(0.001, min(2.0, 5.0 - self.lookup_seconds)), check=False,
            )
            if membership.returncode != 0:
                return None
            size = 0
            lines = 0
            last = b""
            with resolved.open("rb") as source:
                while chunk := source.read(64 * 1024):
                    size += len(chunk)
                    if size > MAX_SOURCE_FILE_BYTES:
                        return None
                    lines += chunk.count(b"\n")
                    last = chunk[-1:]
            after = resolved.stat()
            if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns) or candidate.resolve(strict=True) != resolved:
                return None
            self.line_counts[relative] = lines + (1 if last and last != b"\n" else 0)
            return self.line_counts[relative]
        except (OSError, ValueError, RuntimeError, subprocess.SubprocessError):
            return None
        finally:
            self.lookup_seconds += time.monotonic() - started

    def frame(self, stack: str) -> tuple[str, int] | None:
        if len(stack) > MAX_DIAGNOSTIC_SCAN_CHARS:
            return None
        frames = REPOSITORY_FRAME.findall(stack)
        if len(frames) > MAX_REPOSITORY_FRAMES:
            return None
        for path, line_text in frames:
            normalized = path.replace("\\", "/")
            if any(part in (".", "..") for part in normalized.split("/")):
                continue
            roots = list(re.finditer(r"(?:^|/)((?:src/backend|tests)/)", normalized))
            if len(roots) != 1:
                continue
            relative = normalized[roots[0].start(1):]
            if not SOURCE_PATH_PATTERN.fullmatch(relative):
                continue
            line_count = self._line_count(relative)
            line = int(line_text)
            if line_count is not None and 1 <= line <= line_count:
                return relative, line
        return None

    def http_expected_at(self, relative: str, line: int) -> str | None:
        """Only the already validated first frame's four source lines can prove an HTTP assertion."""
        key = relative, line
        if key in self.http_expected:
            return self.http_expected[key]
        if len(self.http_expected) >= MAX_HTTP_SOURCE_LOOKUPS or self.lookup_seconds >= 5.0:
            return None
        self.http_expected[key] = None
        if not SOURCE_PATH_PATTERN.fullmatch(relative) or self._line_count(relative) is None or line < 1:
            return None
        started = time.monotonic()
        try:
            candidate = self.root / relative
            resolved = candidate.resolve(strict=True)
            if not resolved.is_relative_to(self.root) or not resolved.is_file():
                return None
            before = resolved.stat()
            if before.st_size > MAX_SOURCE_FILE_BYTES:
                return None
            prefix: list[str] = []
            size = 0
            with resolved.open("rb") as source:
                for number, raw in enumerate(source, 1):
                    size += len(raw)
                    if size > MAX_SOURCE_FILE_BYTES:
                        return None
                    prefix.append(raw.decode("utf-8"))
                    if number >= line + MAX_HTTP_SOURCE_LINES - 1:
                        break
            after = resolved.stat()
            if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns) or candidate.resolve(strict=True) != resolved:
                return None
            # Mask from the start of the file so a comment/string opened above the frame
            # cannot turn its contents into a source-backed assertion.
            code = csharp_code_mask("".join(prefix))
            if code is None:
                return None
            snippet = "".join(code.splitlines(keepends=True)[line - 1:line + MAX_HTTP_SOURCE_LINES - 1])
            self.http_expected[key] = static_http_expected(snippet)
            return self.http_expected[key]
        except (OSError, UnicodeError, ValueError, RuntimeError):
            return None
        finally:
            self.lookup_seconds += time.monotonic() - started


def closed_sql_error_code(message: str) -> str | None:
    """Project a provider record only; all unreviewed/ambiguous values stay closed."""
    native_header = SQL_PROVIDER_HEADER in message
    # xUnit 2.9.3's ExceptionUtility.GetMessage omits HResult and prefixes a child
    # with four hyphens plus a space. Use the already bounded linear-chain proof;
    # quoted, branching, unknown-leaf or mixed-format headers assert no SQL number.
    xunit_headers = list(SQL_XUNIT_PROVIDER_HEADER.finditer(message))
    if not native_header and not xunit_headers:
        return None
    if native_header:
        if xunit_headers or message.count(SQL_PROVIDER_HEADER) != 1:
            return "sql_error_unknown"
    else:
        if len(xunit_headers) != 1 or message.count("Microsoft.Data.SqlClient.SqlException") != 1:
            return "sql_error_unknown"
        lines = [line.removesuffix("\r") for line in message.split("\n") if line.strip()]
        root = XUNIT_CAUSE_HEADER.match(lines[0]) if lines else None
        if root is not None and root[1] == "Microsoft.Data.SqlClient.SqlException":
            if any(EXCEPTION_HEADER.match(line.strip()) or line.lstrip(" \t").startswith(("----", "--->")) for line in lines[1:]):
                return "sql_error_unknown"
        elif closed_cause_kind(message) != "sql_client":
            return "sql_error_unknown"
        if any((ord(char) < 32 and char not in "\r\n\t") or 127 <= ord(char) <= 159
               or char in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for char in message):
            return "sql_error_unknown"
    records = list(SQL_ERROR_RECORD.finditer(message))
    if message.count("Error Number:") != 1 or len(records) != 1:
        return "sql_error_unknown"
    number, state, severity = records[0].groups()
    if number not in SQL_ERROR_NUMBERS or int(state) > 255 or int(severity) > 255:
        return "sql_error_unknown"
    return "sql_error_timeout" if number == "-2" else "sql_error_" + number


class SummaryInputFailure(RuntimeError):
    """A fixed, non-sensitive input failure that may be published as JSON."""

    def __init__(
        self,
        category: str,
        trx_file_count: int,
        input_byte_count: int | None,
    ) -> None:
        super().__init__(category)
        self.category = category
        self.trx_file_count = trx_file_count
        self.input_byte_count = input_byte_count


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


class RejectedXml(RuntimeError):
    """An XML shape that cannot be processed within the fixed safety bounds."""


def bounded_attribute(attributes: dict[str, str], name: str) -> str:
    value = attributes.get(name, "")
    if len(value) > MAX_METADATA_CHARS:
        raise RejectedXml("metadata limit exceeded")
    return value


def stream_xml(path: Path, handler: object) -> None:
    parser = expat.ParserCreate(namespace_separator="}")
    depth = 0

    def start_element(name: str, attributes: dict[str, str]) -> None:
        nonlocal depth
        depth += 1
        if depth > MAX_XML_DEPTH:
            raise RejectedXml("XML depth limit exceeded")
        handler.start(local_name(name), attributes, depth)

    def end_element(name: str) -> None:
        nonlocal depth
        handler.end(local_name(name), depth)
        depth -= 1

    def reject_declaration(*_arguments: object) -> None:
        raise RejectedXml("DTD and entity declarations are forbidden")

    def reject_external_entity(*_arguments: object) -> int:
        raise RejectedXml("external entities are forbidden")

    parser.StartElementHandler = start_element
    parser.EndElementHandler = end_element
    parser.CharacterDataHandler = handler.data
    parser.StartDoctypeDeclHandler = reject_declaration
    parser.EntityDeclHandler = reject_declaration
    parser.UnparsedEntityDeclHandler = reject_declaration
    parser.ExternalEntityRefHandler = reject_external_entity

    with path.open("rb") as stream:
        while chunk := stream.read(STREAM_CHUNK_BYTES):
            parser.Parse(chunk, False)
    parser.Parse(b"", True)


class DefinitionCollector:
    def __init__(self) -> None:
        self.methods: dict[str, str] = {}
        self.definition_count = 0
        self.unit_test_depth: int | None = None
        self.test_id = ""
        self.candidates: list[tuple[str, str]] = []

    def start(
        self, name: str, attributes: dict[str, str], depth: int
    ) -> None:
        if name == "UnitTest":
            if self.unit_test_depth is not None:
                raise RejectedXml("nested UnitTest metadata")
            self.definition_count += 1
            if self.definition_count > MAX_TEST_DEFINITIONS:
                raise RejectedXml("test definition limit exceeded")
            self.unit_test_depth = depth
            self.test_id = bounded_attribute(attributes, "id")
            self.candidates = []
        elif name == "TestMethod" and self.unit_test_depth is not None:
            class_name = bounded_attribute(attributes, "className")
            method_name = bounded_attribute(attributes, "name")
            if len(self.candidates) < 2:
                self.candidates.append((class_name, method_name))

    def end(self, name: str, depth: int) -> None:
        if name != "UnitTest" or depth != self.unit_test_depth:
            return
        if self.test_id and len(self.candidates) == 1:
            class_name, method_name = self.candidates[0]
            if CLASS_PATTERN.fullmatch(class_name) and METHOD_PATTERN.fullmatch(
                method_name
            ):
                self.methods[self.test_id] = f"{class_name}.{method_name}"
        self.unit_test_depth = None
        self.test_id = ""
        self.candidates = []

    def data(self, _text: str) -> None:
        return


class ClosedDiagnosticMarkerScanner:
    """Recognize one closed marker without retaining surrounding message text."""

    def __init__(self, prefix: str = DIAGNOSTIC_MARKER_PREFIX,
                 codes: frozenset[str] = DIAGNOSTIC_CODES, *, repeated_same: bool = False,
                 reject_unknown: bool = False) -> None:
        self.prefix = prefix
        self.codes = codes
        self.repeated_same = repeated_same
        self.reject_unknown = reject_unknown
        self.prefix_index = 0
        self.code: list[str] = []
        self.collecting = False
        self.discarding = False
        self.found: str | None = None
        self.ambiguous = False

    def feed(self, text: str, maximum_chars: int) -> int:
        consumed = 0
        for character in text:
            if consumed >= maximum_chars:
                break
            consumed += 1
            self._feed_character(character)
        return consumed

    def finish(self) -> str | None:
        if self.collecting:
            self._finish_code()
        return None if self.ambiguous else self.found

    def _feed_character(self, character: str) -> None:
        if self.collecting:
            if character.isascii() and (character.islower() or character.isdigit() or character == "_"):
                if not self.discarding and len(self.code) < MAX_DIAGNOSTIC_CODE_CHARS:
                    self.code.append(character)
                else:
                    self.discarding = True
                return
            self._finish_code()

        expected = self.prefix[self.prefix_index]
        if character == expected:
            self.prefix_index += 1
            if self.prefix_index == len(self.prefix):
                self.prefix_index = 0
                self.collecting = True
                self.discarding = False
                self.code = []
            return
        self.prefix_index = 1 if character == self.prefix[0] else 0

    def _finish_code(self) -> None:
        candidate = "" if self.discarding else "".join(self.code)
        if candidate in self.codes:
            if self.found is None and not self.ambiguous:
                self.found = candidate
            elif not (self.repeated_same and candidate == self.found and not self.ambiguous):
                self.found = None
                self.ambiguous = True
        elif self.reject_unknown:
            self.found = None
            self.ambiguous = True
        self.collecting = False
        self.discarding = False
        self.code = []


SQL_MARKER_PREFIX = "CI_SAFE_SQL_ERROR:"
FRAMEWORK_MARKER_PREFIX = "CI_SAFE_FRAMEWORK_ORIGIN:"
FRAMEWORK_MARKER_CODES = frozenset({"dependency_injection", "ef_query", "json", "unknown"})


def closed_framework_marker(text: str) -> str | None:
    if FRAMEWORK_MARKER_PREFIX not in text:
        return None
    if any((ord(c) < 32 and c not in "\r\n\t") or 127 <= ord(c) <= 159
           or c in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for c in text):
        return "unknown"
    scanner = ClosedDiagnosticMarkerScanner(FRAMEWORK_MARKER_PREFIX, FRAMEWORK_MARKER_CODES,
                                            repeated_same=True, reject_unknown=True)
    scanner.feed(text, MAX_DIAGNOSTIC_SCAN_CHARS)
    code = scanner.finish()
    return "unknown" if scanner.ambiguous else code
SQL_MARKER_CODES = frozenset({"sql_error_" + n for n in SQL_ERROR_NUMBERS if n != "-2"}
                             | {"sql_error_timeout", "sql_error_unknown"})


def closed_sql_marker(text: str) -> str | None:
    # Reuse the bounded closed scanner independently of stage diagnostics.
    if SQL_MARKER_PREFIX not in text:
        return None
    if any((ord(c) < 32 and c not in "\r\n\t") or 127 <= ord(c) <= 159
           or c in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for c in text):
        return "sql_error_unknown"
    scanner = ClosedDiagnosticMarkerScanner(SQL_MARKER_PREFIX, SQL_MARKER_CODES,
                                            repeated_same=True, reject_unknown=True)
    scanner.feed(text, MAX_DIAGNOSTIC_SCAN_CHARS)
    code = scanner.finish()
    return "sql_error_unknown" if scanner.ambiguous else code


class ResultCollector:
    def __init__(self, methods: dict[str, str], repository_sources: RepositorySourceResolver | None = None) -> None:
        self.methods = methods
        self.repository_sources = repository_sources or RepositorySourceResolver()
        self.totals: Counter[str] = Counter()
        self.failures: Counter[FailureKey] = Counter()
        self.result_depth: int | None = None
        self.failure_identity: tuple[str | None, str] | None = None
        self.output_depth: int | None = None
        self.error_info_depth: int | None = None
        self.message_depth: int | None = None
        self.message_scanner: ClosedDiagnosticMarkerScanner | None = None
        self.message_parts: list[str] = []
        self.message_has_unexpected_child = False
        self.message_chars = 0
        self.message_overflow = False
        self.stdout_depth: int | None = None
        self.stdout_scanner: ClosedDiagnosticMarkerScanner | None = None
        self.stdout_chars = 0
        self.stdout_overflow = False
        self.stdout_has_unexpected_child = False
        self.stdout_parts: list[str] = []
        self.stdout_count = 0
        self.stdout_exception_block: str | None = None
        self.exception_kind: str | None = None
        self.cause_kind: str | None = None
        self.assertion_kind: str | None = None
        self.http_status_names: tuple[str, str] | None = None
        self.stack_depth: int | None = None
        self.stack_parts: list[str] = []
        self.stack_chars = 0
        self.stack_rejected = False
        self.message_count = 0
        self.message_source_frame: tuple[str, int] | None = None
        self.stack_source_frame: tuple[str, int] | None = None
        self.source_path: str | None = None
        self.source_line: int | None = None
        self.source_frame_scope: str | None = None
        self.stack_count = 0
        self.sql_error_code: str | None = None
        self.sql_marker_code: str | None = None
        self.sql_record_conflict = False
        self.sql_marker_rejected = False
        self.framework_origin: str | None = None
        self.diagnostic_code: str | None = None
        self.diagnostic_ambiguous = False

    def start(
        self, name: str, attributes: dict[str, str], _depth: int
    ) -> None:
        if name == "UnitTestResult":
            if self.result_depth is not None:
                raise RejectedXml("nested UnitTestResult")
            self.totals["total"] += 1
            if self.totals["total"] > MAX_TEST_RESULTS:
                raise RejectedXml("test result limit exceeded")
            test_id = bounded_attribute(attributes, "testId")
            outcome = bounded_attribute(attributes, "outcome")
            status, category = result_category(outcome)
            self.totals[status] += 1
            self.result_depth = _depth
            self.failure_identity = (
                (self.methods.get(test_id), category) if category is not None else None
            )
            self.stdout_depth = None
            self.stdout_scanner = None
            self.stdout_chars = 0
            self.stdout_overflow = False
            self.stdout_has_unexpected_child = False
            self.stdout_parts = []
            self.stdout_count = 0
            self.stdout_exception_block = None
            self.exception_kind = None
            self.cause_kind = None
            self.assertion_kind = None
            self.http_status_names = None
            self.stack_depth = None
            self.stack_parts = []
            self.stack_chars = 0
            self.stack_rejected = False
            self.message_count = 0
            self.message_source_frame = None
            self.stack_source_frame = None
            self.source_path = None
            self.source_line = None
            self.source_frame_scope = None
            self.stack_count = 0
            self.sql_error_code = None
            self.sql_marker_code = None
            self.sql_record_conflict = False
            self.sql_marker_rejected = False
            self.framework_origin = None
            self.diagnostic_code = None
            self.diagnostic_ambiguous = False
        elif self.stack_depth is not None and _depth > self.stack_depth:
            self.stack_rejected = True
        elif self.message_depth is not None and _depth > self.message_depth:
            self.message_has_unexpected_child = True
        elif self.stdout_depth is not None and _depth > self.stdout_depth:
            self.stdout_has_unexpected_child = True
        elif (
            self.result_depth is not None
            and name == "Output"
            and _depth == self.result_depth + 1
        ):
            self.output_depth = _depth
        elif (
            self.output_depth is not None
            and name == "ErrorInfo"
            and _depth == self.output_depth + 1
        ):
            self.error_info_depth = _depth
        elif (
            self.failure_identity is not None
            and self.output_depth is not None
            and name == "StdOut"
            and _depth == self.output_depth + 1
        ):
            self.stdout_depth = _depth
            self.stdout_count += 1
            self.stdout_parts = []
            self.stdout_exception_block = None
            self.stdout_scanner = ClosedDiagnosticMarkerScanner()
            self.stdout_chars = 0
            self.stdout_overflow = False
        elif (
            self.failure_identity is not None
            and self.error_info_depth is not None
            and name == "StackTrace"
            and _depth == self.error_info_depth + 1
        ):
            self.stack_depth = _depth
            self.stack_parts = []
            self.stack_chars = 0
            self.stack_rejected = False
            self.stack_count += 1
        elif (
            self.failure_identity is not None
            and self.error_info_depth is not None
            and name == "Message"
            and _depth == self.error_info_depth + 1
        ):
            self.message_count += 1
            self.message_depth = _depth
            self.message_scanner = ClosedDiagnosticMarkerScanner()
            self.message_parts = []
            self.message_has_unexpected_child = False
            self.message_chars = 0
            self.message_overflow = False

    def end(self, name: str, depth: int) -> None:
        if name == "StackTrace" and depth == self.stack_depth:
            self.stack_source_frame = None
            self.source_line = None
            self.source_frame_scope = None
            if not self.stack_rejected and self.stack_count == 1 and self.failure_identity is not None:
                stack = "".join(self.stack_parts)
                self.source_line, self.source_frame_scope = matching_source_frame(stack, self.failure_identity[0])
                self.stack_source_frame = self.repository_sources.frame(stack)
            self.stack_depth = None
            self.stack_parts = []
            self.stack_chars = 0
        elif name == "StdOut" and depth == self.stdout_depth:
            code = None
            if (
                not self.stdout_overflow
                and not self.stdout_has_unexpected_child
                and self.stdout_scanner is not None
            ):
                code = self.stdout_scanner.finish()
            if (
                self.stdout_overflow
                or self.stdout_has_unexpected_child
                or (
                    self.stdout_scanner is not None
                    and self.stdout_scanner.ambiguous
                )
            ):
                self._reject_diagnostic()
            else:
                self._accept_diagnostic(code)
            if (self.stdout_count == 1 and not self.stdout_overflow
                    and not self.stdout_has_unexpected_child):
                self.stdout_exception_block = closed_stdout_exception_block("".join(self.stdout_parts))
                self._accept_sql_marker(closed_sql_marker("".join(self.stdout_parts)))
                self.framework_origin = closed_framework_marker("".join(self.stdout_parts))
            elif self.stdout_count != 1 or self.stdout_overflow or self.stdout_has_unexpected_child:
                self.sql_marker_rejected = True
                self.framework_origin = None
                if self.sql_marker_code is not None or SQL_MARKER_PREFIX in "".join(self.stdout_parts):
                    self._accept_sql_marker("sql_error_unknown")
            self.stdout_parts = []
            self.stdout_depth = None
            self.stdout_scanner = None
            self.stdout_chars = 0
            self.stdout_overflow = False
            self.stdout_has_unexpected_child = False
        elif name == "Message" and depth == self.message_depth:
            code = None
            if not self.message_overflow and not self.message_has_unexpected_child and self.message_scanner is not None:
                code = self.message_scanner.finish()
            if (
                self.message_overflow
                or self.message_has_unexpected_child
                or code in FINANCE_WORK_LEGACY_DIAGNOSTIC_CODES
                or (
                    self.message_scanner is not None
                    and self.message_scanner.ambiguous
                )
            ):
                self._reject_diagnostic()
            else:
                self._accept_diagnostic(code)
            kind = None
            if not self.message_overflow and not self.message_has_unexpected_child:
                message = "".join(self.message_parts)
                self._accept_sql_marker(closed_sql_marker(message))
                if self.message_count == 1:
                    self.message_source_frame = self.repository_sources.frame(message)
                kind = closed_assertion_kind(message)
                exception = closed_exception_kind(message)
                self.cause_kind = closed_cause_kind(message) if self.message_count == 1 else None
                self.http_status_names = closed_http_status_names(message) if self.message_count == 1 else None
                if exception is not None:
                    self.exception_kind = exception if self.exception_kind is None else "unknown"
            if kind is not None:
                self.assertion_kind = kind if self.assertion_kind is None else "unknown"
            if not self.message_overflow and not self.message_has_unexpected_child:
                sql_code = closed_sql_error_code("".join(self.message_parts))
                if sql_code is not None:
                    if ((sql_code == "sql_error_unknown" and "Error Number:" in "".join(self.message_parts))
                            or self.sql_error_code not in (None, sql_code)):
                        self.sql_record_conflict = True
                    self.sql_error_code = sql_code if self.sql_error_code is None else "sql_error_unknown"
            if self.message_count != 1 or self.message_overflow or self.message_has_unexpected_child:
                self.sql_marker_rejected = True
                if self.sql_marker_code is not None or SQL_MARKER_PREFIX in "".join(self.message_parts):
                    self._accept_sql_marker("sql_error_unknown")
                self.message_source_frame = None
                self.cause_kind = None
                self.http_status_names = None
            self.message_parts = []
            self.message_has_unexpected_child = False
            self.message_depth = None
            self.message_scanner = None
            self.message_chars = 0
            self.message_overflow = False
        elif name == "ErrorInfo" and depth == self.error_info_depth:
            self.error_info_depth = None
        elif name == "Output" and depth == self.output_depth:
            self.output_depth = None
        elif name == "UnitTestResult" and depth == self.result_depth:
            if self.failure_identity is not None:
                test_fqn, category = self.failure_identity
                diagnostic = None if self.diagnostic_ambiguous else self.diagnostic_code
                if (
                    diagnostic in FINANCE_WORK_LEGACY_DIAGNOSTIC_CODES
                    and test_fqn != FINANCE_WORK_LEGACY_TEST_FQN
                ):
                    diagnostic = None
                # Inner exception Message frames precede the outer wrapper stack.
                if self.message_source_frame is not None:
                    self.source_path, self.source_line = self.message_source_frame
                    self.source_frame_scope = "repository_message_frame"
                elif self.stack_source_frame is not None:
                    self.source_path, self.source_line = self.stack_source_frame
                    self.source_frame_scope = "repository_source"
                primary_frame_selected = self.source_path is not None
                # ErrorInfo remains primary. Failed native StdOut can fill a
                # missing closed diagnostic, but cannot certify a job or cause.
                block = (self.stdout_exception_block if self.stdout_count == 1
                         and category == "assertion_or_test_failure" else None)
                stdout_frame = None
                if block is not None:
                    exception = closed_exception_kind(block)
                    cause = closed_cause_kind(block)
                    if self.exception_kind in (None, "unknown") and exception in EXCEPTION_KINDS.values():
                        self.exception_kind = exception
                    if self.cause_kind in (None, "unknown") and cause in EXCEPTION_KINDS.values():
                        self.cause_kind = cause
                    sql_code = closed_sql_error_code(block)
                    if sql_code is not None:
                        if ((sql_code == "sql_error_unknown" and "Error Number:" in block)
                                or (self.sql_error_code not in (None, "sql_error_unknown", sql_code))):
                            self.sql_record_conflict = True
                        self.sql_error_code = (sql_code if self.sql_error_code in (None, sql_code)
                                               else "sql_error_unknown")
                    if not primary_frame_selected:
                        stdout_frame = self.repository_sources.frame(block)
                        if stdout_frame is not None:
                            self.source_path, self.source_line = stdout_frame
                            self.source_frame_scope = "repository_stdout_frame"
                if category == "assertion_or_test_failure" and self.sql_marker_code is not None:
                    # Missing native ToString records are not contradictory numbers.
                    # Known ErrorInfo/StdOut records must agree with the typed marker.
                    self.sql_error_code = (self.sql_marker_code
                        if not self.sql_record_conflict and self.sql_error_code in (None, "sql_error_unknown", self.sql_marker_code)
                        else "sql_error_unknown")
                http_expected = http_actual = None
                if (self.http_status_names is not None and self.source_path is not None and self.source_line is not None
                        and self.source_frame_scope != "repository_stdout_frame"):
                    expected_name, actual_name = self.http_status_names
                    if self.repository_sources.http_expected_at(self.source_path, self.source_line) == expected_name:
                        http_expected, http_actual = HTTP_STATUS_CODES[expected_name], HTTP_STATUS_CODES[actual_name]
                if block is not None and primary_frame_selected:
                    # Optional observation runs after primary HTTP proof so it cannot consume that lookup budget.
                    stdout_frame = self.repository_sources.frame(block)
                self.failures[(test_fqn, category, diagnostic, self.sql_error_code, self.assertion_kind, self.source_line, self.exception_kind, self.source_frame_scope, self.source_path, self.cause_kind, http_expected, http_actual,
                               stdout_frame[0] if stdout_frame else None, stdout_frame[1] if stdout_frame else None,
                               self.framework_origin)] += 1
            self.result_depth = None
            self.failure_identity = None
            self.output_depth = None
            self.error_info_depth = None
            self.message_depth = None
            self.message_scanner = None
            self.message_chars = 0
            self.message_overflow = False
            self.stdout_depth = None
            self.stdout_scanner = None
            self.stdout_chars = 0
            self.stdout_overflow = False
            self.stdout_has_unexpected_child = False
            self.stdout_parts = []
            self.stdout_exception_block = None
            self.diagnostic_code = None
            self.diagnostic_ambiguous = False

    def data(self, text: str) -> None:
        if self.stack_depth is not None:
            remaining = MAX_DIAGNOSTIC_SCAN_CHARS - self.stack_chars
            if remaining <= 0:
                if text:
                    self.stack_rejected = True
                return
            if remaining < len(text):
                self.stack_rejected = True
            if text:
                self.stack_parts.append(text[:remaining])
            self.stack_chars += min(len(text), remaining)
            return
        if self.stdout_scanner is not None:
            remaining = MAX_DIAGNOSTIC_SCAN_CHARS - self.stdout_chars
            if remaining <= 0:
                if text:
                    self.stdout_overflow = True
                return
            self.stdout_parts.append(text[:remaining])
            consumed = self.stdout_scanner.feed(text, remaining)
            self.stdout_chars += consumed
            if consumed < len(text):
                self.stdout_overflow = True
            return
        if self.message_scanner is not None:
            remaining = MAX_DIAGNOSTIC_SCAN_CHARS - self.message_chars
            if remaining <= 0:
                if text:
                    self.message_overflow = True
                return
            self.message_parts.append(text[:remaining])
            consumed = self.message_scanner.feed(text, remaining)
            self.message_chars += consumed
            if consumed < len(text):
                self.message_overflow = True

    def _accept_sql_marker(self, code: str | None) -> None:
        if code is not None:
            self.sql_marker_code = (code if not self.sql_marker_rejected and self.sql_marker_code in (None, code)
                                    else "sql_error_unknown")

    def _accept_diagnostic(self, code: str | None) -> None:
        if code is None:
            return
        if self.diagnostic_code is None and not self.diagnostic_ambiguous:
            self.diagnostic_code = code
        else:
            self.diagnostic_code = None
            self.diagnostic_ambiguous = True

    def _reject_diagnostic(self) -> None:
        self.diagnostic_code = None
        self.diagnostic_ambiguous = True


def result_category(outcome: str) -> tuple[str, str | None]:
    normalized = outcome.strip().lower()
    if normalized in PASSED_OUTCOMES:
        return "passed", None
    if normalized in SKIPPED_OUTCOMES:
        return "skipped", None
    return "failed", FAILURE_CATEGORIES.get(normalized, "unknown_outcome")


def trx_input_size(path: Path) -> int:
    if path.is_symlink():
        raise SummaryInputFailure("unparseable_input", 1, None)
    try:
        input_byte_count = path.stat().st_size
    except OSError as exception:
        raise SummaryInputFailure("unparseable_input", 1, None) from exception
    if input_byte_count > MAX_TRX_BYTES:
        raise SummaryInputFailure("oversized_input", 1, input_byte_count)
    return input_byte_count


def parse_trx(
    path: Path, input_byte_count: int | None = None, repository_sources: RepositorySourceResolver | None = None
) -> tuple[Counter[str], Counter[FailureKey]]:
    if input_byte_count is None:
        input_byte_count = trx_input_size(path)
    try:
        definitions = DefinitionCollector()
        stream_xml(path, definitions)
        results = ResultCollector(definitions.methods, repository_sources)
        stream_xml(path, results)
    except (RejectedXml, expat.ExpatError, OSError) as exception:
        raise SummaryInputFailure(
            "unparseable_input", 1, input_byte_count
        ) from exception

    if results.totals["total"] == 0:
        raise SummaryInputFailure("no_results", 1, input_byte_count)
    return results.totals, results.failures


def build_summary(
    trx_paths: list[Path],
    source_head: str,
    tested_commit: str,
    job: str,
    phase: str,
    failure_group_limit: int,
) -> dict[str, object]:
    for label, value in (("source head", source_head), ("tested commit", tested_commit)):
        if not HEAD_PATTERN.fullmatch(value):
            raise RuntimeError(f"{label} must be a 40-character hexadecimal commit id.")
    for label, value in (("job", job), ("phase", phase)):
        if not LABEL_PATTERN.fullmatch(value):
            raise RuntimeError(f"{label} must be a canonical lower-case label.")
    if not 1 <= failure_group_limit <= 200:
        raise RuntimeError("Failure group limit must be between 1 and 200.")
    if not trx_paths or len(trx_paths) > MAX_TRX_FILES:
        raise SummaryInputFailure("input_count", len(trx_paths), None)

    try:
        input_sizes = [trx_input_size(path) for path in trx_paths]
        total_input_bytes = sum(input_sizes)
        if total_input_bytes > MAX_TOTAL_TRX_BYTES:
            raise SummaryInputFailure(
                "oversized_input", len(trx_paths), total_input_bytes
            )
    except SummaryInputFailure as failure:
        raise SummaryInputFailure(
            failure.category,
            len(trx_paths),
            failure.input_byte_count,
        ) from failure

    totals: Counter[str] = Counter()
    execution_phase_totals = {name: Counter() for name in ("representative", "fullRegression", "other")}
    has_representative_input = False
    failures: Counter[FailureKey] = Counter()
    repository_sources = RepositorySourceResolver()
    for path, input_byte_count in zip(trx_paths, input_sizes, strict=True):
        try:
            file_totals, file_failures = parse_trx(path, input_byte_count, repository_sources)
        except SummaryInputFailure as failure:
            raise SummaryInputFailure(
                failure.category, len(trx_paths), failure.input_byte_count
            ) from failure
        totals.update(file_totals)
        # File names partition observed executions only; they do not certify a
        # phase ran to completion or met any acceptance requirement.
        if re.fullmatch(r"broad-[ABC]\.representative\.batch-[0-9]{4}\.trx", path.name):
            execution_phase = "representative"
            has_representative_input = True
        elif re.fullmatch(r"broad-[ABC]\.batch-[0-9]{4}\.trx", path.name):
            execution_phase = "fullRegression"
        else:
            execution_phase = "other"
        execution_phase_totals[execution_phase].update(file_totals)
        failures.update(file_failures)

    unresolved_failure_count = sum(
        count for key, count in failures.items() if key[0] is None
    )
    safe_groups = sorted(
        (
            {
                **{"testFqn": test_fqn, "category": category, "count": count},
                **({"diagnosticCode": diagnostic_code} if diagnostic_code is not None else {}),
                **({"sqlErrorCode": sql_error_code} if sql_error_code is not None else {}),
                **({"assertionKind": assertion_kind} if assertion_kind is not None else {}),
                **({"exceptionKind": exception_kind} if exception_kind is not None else {}),
                **({"frameworkOrigin": framework_origin} if framework_origin is not None else {}),
                **({"causeKind": cause_kind} if cause_kind is not None else {}),
                **({"sourceLine": source_line} if source_line is not None else {}),
                **({"sourceFrameScope": source_frame_scope} if source_frame_scope is not None else {}),
                **({"sourcePath": source_path} if source_path is not None else {}),
                **({"stdoutSourcePath": stdout_source_path, "stdoutSourceLine": stdout_source_line,
                    "stdoutSourceFrameScope": "repository_stdout_frame"}
                   if stdout_source_path is not None and stdout_source_line is not None else {}),
                **({"httpExpectedStatus": http_expected, "httpActualStatus": http_actual} if http_expected is not None and http_actual is not None else {}),
            }
            for (test_fqn, category, diagnostic_code, sql_error_code, assertion_kind, source_line, exception_kind, source_frame_scope, source_path, cause_kind, http_expected, http_actual, stdout_source_path, stdout_source_line, framework_origin), count in failures.items()
            if test_fqn is not None
        ),
        key=lambda item: (
            str(item["testFqn"]), str(item["category"]), str(item.get("diagnosticCode", "")), str(item.get("sqlErrorCode", "")), str(item.get("assertionKind", "")), int(item.get("sourceLine", 0)), str(item.get("exceptionKind", "")), str(item.get("sourceFrameScope", "")), str(item.get("sourcePath", "")), str(item.get("causeKind", "")), int(item.get("httpExpectedStatus", 0)), int(item.get("httpActualStatus", 0)), str(item.get("stdoutSourcePath", "")), int(item.get("stdoutSourceLine", 0))
        ),
    )
    reported_groups = safe_groups[:failure_group_limit]
    return {
        "schemaVersion": 2,
        **TRX_EVIDENCE_SCOPE,
        "sourceHead": source_head.lower(),
        "testedCommit": tested_commit.lower(),
        "job": job,
        "phase": phase,
        "totals": {
            "total": totals["total"],
            "passed": totals["passed"],
            "failed": totals["failed"],
            "skipped": totals["skipped"],
        },
        **({"executionPhaseTotals": {
            name: {key: counts[key] for key in ("total", "passed", "failed", "skipped")}
            for name, counts in execution_phase_totals.items()
        }} if has_representative_input else {}),
        "failureGroups": reported_groups,
        "unresolvedFailureCount": unresolved_failure_count,
        "truncatedFailureGroupCount": max(0, len(safe_groups) - len(reported_groups)),
        "trxFileCount": len(trx_paths),
    }


def build_failure_summary(
    source_head: str,
    tested_commit: str,
    job: str,
    phase: str,
    failure: SummaryInputFailure,
) -> dict[str, object]:
    return {
        "schemaVersion": 2,
        **TRX_EVIDENCE_SCOPE,
        "sourceHead": source_head.lower(),
        "testedCommit": tested_commit.lower(),
        "job": job,
        "phase": phase,
        "totals": None,
        "failureGroups": [],
        "unresolvedFailureCount": None,
        "truncatedFailureGroupCount": None,
        "trxFileCount": failure.trx_file_count,
        "diagnostic": {
            "category": failure.category,
            "trxFileCount": failure.trx_file_count,
            "inputByteCount": failure.input_byte_count,
        },
    }


def write_summary(output: Path, summary: dict[str, object]) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(
        json.dumps(summary, indent=2, sort_keys=True) + "\n", encoding="utf-8"
    )


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trx-directory", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--source-head", required=True)
    parser.add_argument("--tested-commit", required=True)
    parser.add_argument("--job", required=True)
    parser.add_argument("--phase", required=True)
    parser.add_argument(
        "--failure-group-limit", type=int, default=DEFAULT_FAILURE_GROUP_LIMIT
    )
    return parser.parse_args()


def produce(args: argparse.Namespace) -> int:
    trx_paths = sorted(args.trx_directory.rglob("*.trx"))
    try:
        summary = build_summary(
            trx_paths,
            args.source_head,
            args.tested_commit,
            args.job,
            args.phase,
            args.failure_group_limit,
        )
    except SummaryInputFailure as failure:
        write_summary(
            args.output,
            build_failure_summary(
                args.source_head,
                args.tested_commit,
                args.job,
                args.phase,
                failure,
            ),
        )
        print(
            f"CI_SAFE_TEST_SUMMARY: FAIL category={failure.category} "
            "scope=observed_trx_results_only groupCompleteness=unknown "
            "jobAcceptance=not_evaluated",
            file=sys.stderr,
        )
        return 1

    write_summary(args.output, summary)
    print(
        "CI_SAFE_TEST_SUMMARY: "
        f"job={args.job} phase={args.phase} total={summary['totals']['total']} "
        f"failed={summary['totals']['failed']} skipped={summary['totals']['skipped']} "
        "scope=observed_trx_results_only groupCompleteness=unknown "
        "jobAcceptance=not_evaluated"
    )
    return 0


def main() -> int:
    return produce(parse_args())


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except RuntimeError as exception:
        print(f"CI_SAFE_TEST_SUMMARY: FAIL {exception}", file=sys.stderr)
        raise SystemExit(1) from exception
