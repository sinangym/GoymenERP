from __future__ import annotations

import contextlib
import importlib.util
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import uuid
from unittest import mock


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
MODULE_PATH = REPOSITORY_ROOT / "tools" / "verify_rcsi_relational_acceptance.py"
SPEC = importlib.util.spec_from_file_location("verify_rcsi_relational_acceptance", MODULE_PATH)
assert SPEC is not None and SPEC.loader is not None
VERIFIER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(VERIFIER)


def broad_trx(executions: dict[str, int], outcome: str = "Passed") -> str:
    """A TRX with one result per execution (theory rows carry their arguments) and exact counters."""
    results = []
    definitions = []
    for name, count in executions.items():
        test_id = str(uuid.uuid5(uuid.NAMESPACE_URL, name))
        class_name, method_name = name.rsplit(".", 1)
        definitions.append(f'<UnitTest id="{test_id}"><TestMethod className="{class_name}" name="{method_name}" /></UnitTest>')
        for row in range(count):
            display = name if count == 1 else f'{name}(row: {row})'
            execution_id = str(uuid.uuid5(uuid.NAMESPACE_URL, f"{name}/{row}"))
            results.append(f'<UnitTestResult testId="{test_id}" executionId="{execution_id}" testName="{display}" outcome="{outcome}" />')
    total = sum(executions.values())
    return (
        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
        + "".join(results)
        + '</Results><TestDefinitions>' + ''.join(definitions) + '</TestDefinitions>'
        + f'<ResultSummary><Counters total="{total}" executed="{total}" '
        f'passed="{total}" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" '
        'notExecuted="0" /></ResultSummary></TestRun>'
    )


class VerifyRcsiRelationalAcceptanceTests(unittest.TestCase):
    def test_exact_discovery_is_accepted(self) -> None:
        output = "\n".join(f"    {name}" for name in VERIFIER.EXPECTED_TESTS)
        VERIFIER.verify_discovery(output)

    def test_missing_discovery_is_rejected(self) -> None:
        output = "\n".join(VERIFIER.EXPECTED_TESTS[:-1])
        with self.assertRaisesRegex(RuntimeError, "exactly the fourteen"):
            VERIFIER.verify_discovery(output)

    def test_exact_trx_counters_are_accepted(self) -> None:
        self._verify_trx(
            '<TestRun xmlns="urn:test"><ResultSummary><Counters total="14" '
            'executed="14" passed="14" failed="0" error="0" timeout="0" '
            'aborted="0" inconclusive="0" notExecuted="0" />'
            "</ResultSummary></TestRun>",
            14,
        )

    def test_skipped_or_missing_counter_is_rejected(self) -> None:
        with self.assertRaisesRegex(RuntimeError, "skipped=0"):
            self._verify_trx(
                '<TestRun><Counters total="9" executed="8" passed="8" failed="0" '
                'error="0" timeout="0" aborted="0" inconclusive="0" '
                'notExecuted="1" /></TestRun>',
                9,
            )

    def test_broad_discovery_requires_exact_count_and_all_rcsi_tests(self) -> None:
        broad = list(VERIFIER.BROAD_EXPECTED_TESTS)
        VERIFIER.verify_broad_discovery("\n".join(broad))
        with self.assertRaisesRegex(RuntimeError, "Broad SQL Server"):
            VERIFIER.verify_broad_discovery("\n".join(broad[:-1]))

        substituted = broad[1:] + [
            "GoymenERP.Api.IntegrationTests."
            "ReplacementSqlServerRelationalAcceptanceTests.TrivialPass"
        ]
        with self.assertRaisesRegex(RuntimeError, "exact"):
            VERIFIER.verify_broad_discovery("\n".join(substituted))

    def test_optional_roles_regressions_are_mandatory_in_broad_inventory(self) -> None:
        prefix = "GoymenERP.Api.IntegrationTests."
        required = {
            prefix + "CounterpartyCompanyLinkSqlServerRelationalAcceptanceTests."
            "ExistingParty_CanBeLinkedWithNoRole",
            prefix + "CounterpartyWriteSqlServerRelationalAcceptanceTests."
            "CanCreateCounterpartyWithoutRole",
        }
        optional_prefix = prefix + "CounterpartyOptionalRolesSqlServerRelationalAcceptanceTests."
        required.update(optional_prefix + name for name in (
            "ClientContractGate_BlocksUnnegotiatedWritesAndPreservesSameKeyRetry",
            "ClientContractGate_WithholdsRolelessReadsWithoutLeakingForeignCompanyState",
            "MissingAndZeroRoles_CreateAndLinkShareReplayAndRejectInvalidJson",
            "PreviousSchemaUpgradeAndSafeDown_PreserveLegacyRolesAndDurableReplays",
            "RolelessInactiveAccount_StaleVersionAndPermissionGatesRemainEnforced",
            "RolelessRows_BlockDownBeforeSchemaChanges_AndAllowForwardReapply",
            "RolelessReads_RespectReadOnlyAuthorizationAndCompanyIsolationWithoutCreatingAccounts",
            "RolelessDifferentKeyLinkRace_CreatesOneAccountAndOneAudit",
            "RolelessAuditAndIdempotencyFailures_RollBackAndPermitSameKeyRetry",
        ))
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                discovery = "\n".join(
                    name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                )
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery(discovery)

    def test_broad_inventory_requires_cari_journey_and_rejects_its_omission(self) -> None:
        journey = (
            "GoymenERP.Api.IntegrationTests."
            "CounterpartyJourneySqlServerRelationalAcceptanceTests."
            "CreateFindDetailAndLinkSecondCompany_PreserveIdentityVisibilityAndExactlyOnceEffects"
        )
        self.assertIn(journey, VERIFIER.BROAD_EXPECTED_TESTS)
        without_journey = [name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != journey]
        with self.assertRaisesRegex(RuntimeError, "exact"):
            VERIFIER.verify_broad_discovery("\n".join(without_journey))

    def test_organization_lifecycle_is_mandatory_and_rejects_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "OrganizationLocationLifecycleSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + "ListDetailDeactivateReactivateAndDelayedReplay_ReturnFreshStateAndSingleAuditPerCommand",
            prefix + "ScopedPagingAndRejectedCommands_PreserveLocationAndExposeNoForeignState",
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                discovery = "\n".join(
                    name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                )
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery(discovery)

    def test_product_runtime_sql_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = "GoymenERP.Api.IntegrationTests.ProductGlobalRuntimeSqlServerRelationalAcceptanceTests."
        required = {
            prefix + name for name in (
                "ProductGlobalRuntime_ReadCreateEditReplayAndCompanyIsolation_AreDurable",
                "ProductGlobalRuntime_EachFlushFailureAndLateRevocation_RollBackAllOwners",
                "ProductGlobalRuntime_ConcurrentDuplicateAndSharedPrefixCommands_HaveSingleEffects",
                "ProductGlobalRuntime_TwoEditsStagedAtVersionOne_ProduceOneLateEfConflict",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaises(RuntimeError):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_central_authority_revalidation_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "CentralAuthorityRevalidationSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_revocation_is_measured_inside_the_request_and_refuses_the_next_one",
                "A_standing_grant_is_answered_the_same_by_both_ports_and_an_unknown_name_reads_nothing",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_product_sales_eligibility_authority_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "ProductSalesEligibilityAuthoritySqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_standing_grant_passes_every_fence_with_one_authority_read_per_fence",
                "A_revocation_by_another_request_during_the_read_is_seen_at_the_next_fence",
                "Without_a_grant_the_registered_name_denies_before_any_read",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_inventory_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "InventorySqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "Receipt_issue_block_and_release_are_durable_replayable_audited_and_reconcile",
                "Each_company_sees_only_its_own_labels_and_a_code_is_unique_per_company_only",
                "A_source_causes_one_movement_per_kind_and_a_stock_bearing_label_is_not_received_again",
                "Two_writers_that_read_the_same_piece_cannot_both_commit",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
                "A_source_is_answered_whole_or_line_by_line_never_both",
                "A_whole_and_a_line_movement_racing_for_one_source_cannot_both_commit",
                "A_label_code_has_one_answer_under_the_code_column_collation",
                "A_known_cost_offered_again_at_another_scale_is_a_replay",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_accounting_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "AccountingSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "Queue_posting_and_replay_are_durable_audited_and_answer_from_stored_facts",
                "Each_company_sees_only_its_own_ledger_and_a_message_id_is_unique_per_company_only",
                "Reversal_and_correction_identities_hold_in_the_store_and_in_the_database",
                "Two_racing_deliveries_of_one_fact_store_one_original_and_the_loser_retries_to_already_posted",
                "A_closed_period_takes_no_posting_and_a_close_racing_a_posting_cannot_both_commit",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
                "Two_racing_overlapping_period_openings_store_one_and_the_loser_retries_to_an_overlap",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_finance_draft_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "FinanceDraftSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_draft_is_saved_reopened_and_saved_again_with_a_fresh_version_and_moves_no_money",
                "A_stale_version_changes_nothing_and_the_same_key_replays_or_conflicts",
                "Company_B_can_neither_see_nor_overwrite_company_A_draft",
                "The_real_unavailable_owners_refuse_every_save_and_store_nothing",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_manufacturing_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "ManufacturingSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "Plan_order_and_facts_are_durable_replayable_audited_and_close_from_stored_facts",
                "A_close_from_stored_facts_reconciles_each_roll_on_its_own",
                "Each_company_sees_only_its_own_orders_and_a_fact_id_is_unique_per_company_only",
                "A_fact_id_is_one_fact_in_the_store_and_in_the_database",
                "Two_writers_that_read_the_same_order_cannot_both_commit",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_finance_bank_account_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "FinanceBankAccountSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_proposal_is_not_usable_until_another_user_approves_it_once_and_moves_no_money",
                "A_legacy_NULL_money_declaration_is_visible_as_undeclared_and_is_refused_on_the_money_path",
                "A_pending_IBAN_never_replaces_the_approved_value_and_only_another_actor_can_approve_it",
                "Company_B_can_neither_see_nor_approve_company_A_account",
                "The_same_key_replays_and_another_payload_or_actor_conflicts",
                "A_currency_outside_the_settings_candidates_or_an_unavailable_source_stores_nothing",
                "Two_racing_approvals_store_one_and_the_database_refuses_a_self_approval",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_finance_reversal_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = "GoymenERP.Api.IntegrationTests."
        required = {
            prefix + "FinanceCommandApiSqlServerRelationalAcceptanceTests."
            "A_reversal_proposal_requires_another_HTTP_user_and_preserves_both_history_links",
            prefix + "FinanceRecordSqlServerRelationalAcceptanceTests."
            "Reversal_requires_another_checker_and_keeps_the_original_with_two_way_history",
            prefix + "FinanceRecordSqlServerRelationalAcceptanceTests."
            "A_closed_reversal_period_refuses_approval_and_writes_no_reversal",
            prefix + "FinanceRecordSqlServerRelationalAcceptanceTests."
            "An_allocated_source_refuses_reversal_approval_and_writes_nothing",
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_inventory_read_api_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "InventoryReadApiSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_reader_with_both_grants_sees_the_label_and_its_stock_position_by_position",
                "Each_read_needs_its_own_grant",
                "Another_companys_label_is_not_found_and_the_company_context_is_required",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_sales_draft_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "SalesDraftSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "A_draft_with_lines_and_slices_is_stored_replayed_and_audited_in_one_save",
                "The_same_key_with_other_content_is_refused_and_a_racing_same_key_loses_cleanly",
                "Company_B_can_neither_see_nor_replay_company_A_draft_and_the_same_key_is_its_own_attempt",
                "A_stored_draft_is_rebuilt_through_the_domain_and_listed_newest_first_with_a_company_bound_cursor",
                "A_save_that_fails_in_the_database_leaves_nothing_behind",
                "A_key_that_differs_only_by_surrounding_whitespace_is_refused_and_never_replays_the_stored_attempt",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_product_shell_capability_case_is_mandatory_and_rejects_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "ProductShellCapabilitySqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "Product_screens_follow_the_global_Product_authority_through_the_real_provider",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_manufacturing_api_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "ManufacturingApiSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "An_authorized_user_plans_approves_orders_records_facts_and_reads_the_roll_balance",
                "Each_endpoint_needs_its_own_grant_and_a_refused_write_stores_nothing",
                "Another_companys_order_is_not_found_and_the_company_comes_only_from_the_context",
                "A_plan_is_read_back_from_storage_under_its_own_grant_and_only_for_the_context_company",
                "Stale_versions_reused_ids_masses_outside_the_profile_and_foreign_work_centers_are_refused",
                "The_idempotency_key_replays_one_attempt_and_refuses_another_request_or_actor",
                "Two_attempts_racing_on_one_key_store_one_command_and_both_answer_it",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_sales_draft_api_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "SalesDraftApiSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "The_draft_routes_answer_only_with_fresh_sales_grants_and_only_for_the_context_company",
                "A_create_reaches_its_real_owners_in_order_and_answers_the_first_refusal_without_storing_anything",
                "A_stored_draft_is_read_by_its_company_only_and_its_cursor_binds_the_company",
                "A_same_key_race_stores_one_draft_and_every_replay_holds_in_the_real_host",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_finance_draft_list_case_is_mandatory_and_rejects_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "FinanceDraftSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "Drafts_are_listed_newest_first_across_pages_with_a_company_bound_cursor",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_finance_draft_api_cases_are_mandatory_and_reject_omission(self) -> None:
        prefix = (
            "GoymenERP.Api.IntegrationTests."
            "FinanceDraftApiSqlServerRelationalAcceptanceTests."
        )
        required = {
            prefix + name for name in (
                "The_draft_routes_answer_only_with_fresh_finance_grants_and_only_for_the_context_company",
                "A_save_reaches_its_real_owners_and_answers_their_refusal_without_storing_anything",
                "Another_companys_draft_is_not_found_and_its_cursor_reads_nothing",
            )
        }
        self.assertTrue(required.issubset(VERIFIER.BROAD_EXPECTED_TESTS))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_global_product_shell_authority_is_mandatory(self) -> None:
        name = (
            "GoymenERP.Api.IntegrationTests."
            "ProductGlobalRuntimeSqlServerRelationalAcceptanceTests."
            "ProductGlobalRuntime_ShellCapabilitiesFollowExplicitGlobalAssignments"
        )
        self.assertIn(name, VERIFIER.BROAD_EXPECTED_TESTS)
        without_shell = [item for item in VERIFIER.BROAD_EXPECTED_TESTS if item != name]
        with self.assertRaisesRegex(RuntimeError, "exact"):
            VERIFIER.verify_broad_discovery("\n".join(without_shell))

    def test_actual_product_shared_snapshot_is_mandatory(self) -> None:
        name = (
            "GoymenERP.Api.IntegrationTests."
            "ProductGlobalRuntimeSqlServerRelationalAcceptanceTests."
            "ProductGlobalRuntime_SharedSnapshotEmitsEmptyAndPopulatedJsonArrays"
        )
        self.assertIn(name, VERIFIER.BROAD_EXPECTED_TESTS)
        without_snapshot = [item for item in VERIFIER.BROAD_EXPECTED_TESTS if item != name]
        with self.assertRaisesRegex(RuntimeError, "exact"):
            VERIFIER.verify_broad_discovery("\n".join(without_snapshot))

    def test_main_repeats_bootstrap_preflight_before_each_dotnet_boundary(self) -> None:
        calls: list[tuple[str, ...]] = []

        def fake_run_checked(
            arguments: list[str], repository_root: Path, **_kwargs: object
        ) -> subprocess.CompletedProcess[str]:
            del repository_root
            calls.append(tuple(arguments))
            if "--list-tests" in arguments:
                return subprocess.CompletedProcess(
                    arguments,
                    0,
                    stdout="\n".join(VERIFIER.BROAD_EXPECTED_TESTS),
                    stderr="",
                )
            if "--logger" in arguments and any(
                argument.startswith("trx;") for argument in arguments
            ):
                results_directory = Path(arguments[arguments.index("--results-directory") + 1])
                logger = next(argument for argument in arguments if argument.startswith("trx;LogFileName="))
                selected = {name.removeprefix("FullyQualifiedName="): VERIFIER.BROAD_EXECUTIONS[name.removeprefix("FullyQualifiedName=")]
                            for name in arguments[arguments.index("--filter") + 1].split("|")}
                (results_directory / logger.split("=", 1)[1]).write_text(
                    broad_trx(selected), encoding="utf-8"
                )
            return subprocess.CompletedProcess(arguments, 0, stdout="", stderr="")

        with (
            mock.patch.object(VERIFIER, "run_checked", side_effect=fake_run_checked),
            mock.patch.object(sys, "argv", [str(MODULE_PATH), "--broad"]),
            mock.patch.dict(
                "os.environ",
                {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "test-only"},
                clear=False,
            ),
        ):
            # SELFTEST: the synthetic run's verdict is captured, never written to the CI log, so the
            # log's only SQLSERVER_RELATIONAL_ACCEPTANCE lines are the real run's.
            with contextlib.redirect_stdout(io.StringIO()) as output:
                self.assertEqual(0, VERIFIER.main())

        lines = output.getvalue().splitlines()
        self.assertEqual(len(VERIFIER.INVENTORY_MODULES) + 1, len(lines))
        for module, line in zip(VERIFIER.INVENTORY_MODULES, lines):
            tests = VERIFIER.BROAD_INVENTORY[module]
            self.assertEqual(
                f"SQLSERVER_RELATIONAL_ACCEPTANCE module={module} tests={len(tests)} "
                f"discovered={len(tests)} executions={sum(tests.values())} "
                f"executed={sum(tests.values())}",
                line,
            )
        self.assertEqual(
            f"SQLSERVER_RELATIONAL_ACCEPTANCE: PASS total={VERIFIER.BROAD_EXECUTION_COUNT} "
            f"passed={VERIFIER.BROAD_EXECUTION_COUNT} failed=0 skipped=0",
            lines[-1],
        )
        self.assertEqual(2 + 2 * len(VERIFIER.plan_sql_batches(VERIFIER.BROAD_EXECUTIONS)), len(calls))
        self.assertIn("tools/validate_dotnet_bootstrap_integrity.py", calls[0])
        self.assertIn("--list-tests", calls[1])
        self.assertIn("tools/validate_dotnet_bootstrap_integrity.py", calls[2])
        self.assertIn("--results-directory", calls[3])

    @staticmethod
    def _verify_trx(contents: str, expected_total: int) -> None:
        with tempfile.TemporaryDirectory(prefix="goymen-rcsi-verifier-unit-") as directory:
            path = Path(directory) / "results.trx"
            path.write_text(contents, encoding="utf-8")
            VERIFIER.verify_trx(path, expected_total)



class RelationalInventoryLoaderTests(unittest.TestCase):
    """The per-module inventory files: grammar, ownership by class prefix, and fail-closed loading."""

    def setUp(self) -> None:
        self._directory = tempfile.TemporaryDirectory(prefix="goymen-relational-inventory-")
        self.root = Path(self._directory.name)
        for module in VERIFIER.INVENTORY_MODULES:
            name = f"{module}.txt"
            (self.root / name).write_text(
                (VERIFIER.INVENTORY_DIRECTORY / name).read_text(encoding="utf-8"),
                encoding="utf-8",
            )

    def tearDown(self) -> None:
        self._directory.cleanup()

    def _append(self, module: str, line: str) -> None:
        path = self.root / f"{module}.txt"
        path.write_text(path.read_text(encoding="utf-8") + line + "\n", encoding="utf-8")

    def _rejects(self, pattern: str) -> None:
        with self.assertRaisesRegex(RuntimeError, pattern):
            VERIFIER.load_broad_inventory(self.root)

    def test_checked_in_files_load_and_the_totals_are_computed_from_them(self) -> None:
        self.assertIsNone(VERIFIER.BROAD_INVENTORY_ERROR)
        self.assertEqual(VERIFIER.BROAD_INVENTORY, VERIFIER.load_broad_inventory(self.root))
        self.assertEqual(tuple(VERIFIER.INVENTORY_MODULES), tuple(VERIFIER.BROAD_INVENTORY))
        self.assertEqual(len(VERIFIER.BROAD_EXPECTED_TESTS), VERIFIER.BROAD_DISCOVERY_COUNT)
        self.assertEqual(
            sum(sum(tests.values()) for tests in VERIFIER.BROAD_INVENTORY.values()),
            VERIFIER.BROAD_EXECUTION_COUNT,
        )

    def test_every_inventory_test_is_mandatory(self) -> None:
        for omitted in VERIFIER.BROAD_EXPECTED_TESTS:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

    def test_every_multi_execution_line_states_its_reason(self) -> None:
        for module in VERIFIER.INVENTORY_MODULES:
            for line in (VERIFIER.INVENTORY_DIRECTORY / f"{module}.txt").read_text(
                encoding="utf-8"
            ).splitlines():
                if line and not line.startswith("#") and " " in line:
                    with self.subTest(line=line):
                        self.assertRegex(line, r"^\S+  x[2-9][0-9]*  # \S")

    def test_classes_map_to_their_module_and_the_cari_journey_is_counterparty(self) -> None:
        prefix = VERIFIER.TEST_NAMESPACE
        self.assertEqual(
            "counterparty",
            VERIFIER.module_of(prefix + "SqlServerRelationalAcceptanceTests.Journey"),
        )
        self.assertEqual(
            "sales",
            VERIFIER.module_of(prefix + "SalesDraftApiSqlServerRelationalAcceptanceTests.Case"),
        )
        self.assertEqual(
            "logistics",
            VERIFIER.module_of(prefix + "LogisticsInstructionSqlServerRelationalAcceptanceTests.Case"),
        )
        self.assertEqual(
            "purchasing",
            VERIFIER.module_of(prefix + "PurchasingOrderSqlServerRelationalAcceptanceTests.Case"),
        )
        self.assertEqual(
            "work",
            VERIFIER.module_of(prefix + "WorkDesiredStateSqlServerRelationalAcceptanceTests.Case"),
        )
        self.assertEqual(
            "platform",
            VERIFIER.module_of(prefix + "ShellCapabilitySqlServerRelationalAcceptanceTests.Case"),
        )
        for module, tests in VERIFIER.BROAD_INVENTORY.items():
            for name in tests:
                with self.subTest(name=name):
                    self.assertEqual(module, VERIFIER.module_of(name))

    def test_a_test_in_another_modules_file_is_rejected(self) -> None:
        self._append(
            "finance",
            VERIFIER.TEST_NAMESPACE + "SalesZzzSqlServerRelationalAcceptanceTests.Misplaced",
        )
        self._rejects("belongs in sales.txt")

    def test_work_inventory_is_exact_mandatory_and_owned(self) -> None:
        prefix = VERIFIER.TEST_NAMESPACE + "WorkDesiredStateSqlServerRelationalAcceptanceTests."
        required = {
            prefix + "Apply_replay_conflict_older_and_unavailable_watermark_are_atomic",
            prefix + "Audit_failure_rolls_back_snapshot_inbox_outbox_and_write_guard_refuses_foreign_rows",
            prefix + "Digest_collision_is_refused_before_SQL_and_preserves_the_first_identity",
            prefix + "Internal_admission_projects_the_single_store_write_and_snapshot_read_has_no_effect",
            prefix + "Same_and_newer_ordinal_races_have_one_CAS_winner_without_blind_overwrite",
            prefix + "Snapshot_read_refuses_company_drift_and_foreign_scope_without_writing",
            prefix + "Snapshot_read_rejects_row_outbox_disagreement_without_recording_an_effect",
            prefix + "Versionless_and_foreign_observations_write_nothing_and_tenant_filter_hides_other_company",
        }
        dispatch_prefix = (
            VERIFIER.TEST_NAMESPACE + "WorkOutboxDispatchSqlServerRelationalAcceptanceTests."
        )
        required |= {
            dispatch_prefix + "Dispatch_delivers_once_per_company_with_cursor_and_inbox_rows_in_real_SQL",
            dispatch_prefix + "Dispatch_state_constraints_and_dedup_key_refuse_bad_rows_in_real_SQL",
            dispatch_prefix + "Down_refuses_while_dispatch_records_exist_and_drops_the_empty_tables",
            dispatch_prefix
            + "Inbox_dedup_key_refuses_the_same_consumer_message_from_another_source_in_real_SQL",
            dispatch_prefix
            + "Notification_Down_allows_an_empty_store_and_preserves_delivery_dedup_and_passivation_history",
            dispatch_prefix
            + "Notification_inbox_is_atomic_idempotent_company_recipient_scoped_and_payload_bound_on_real_sql",
            dispatch_prefix
            + "Notification_retention_passivates_without_delete_or_reactivation_and_retains_policy_evidence_on_real_sql",
            dispatch_prefix
            + "Revival_notification_delivers_sales_and_recorded_purchase_recipients_atomically_and_replays_without_retargeting",
        }
        # Existing native Work SQL facts remain mandatory; none is excluded from discovery.
        required |= {
            dispatch_prefix + "Approval_rule_save_revocation_rolls_back_and_commit_dispose_revocations_withhold_one_original_receipt",
            dispatch_prefix + "Closed_task_and_owner_deleted_memory_require_actual_actors_in_SQL_and_keep_native_receipts_and_history",
            dispatch_prefix + "Collaboration_note_assignment_and_completion_revalidate_after_SQL_save_and_final_transaction_release_without_duplicate_effects",
            dispatch_prefix + "An_owner_decision_event_is_one_per_cycle_and_never_before_the_cycle_began",
            dispatch_prefix + "Approval_follow_up_rows_are_one_per_cycle_and_step_and_a_reminder_needs_a_due_time_and_a_recipient",
            dispatch_prefix + "Approval_rule_Down_allows_an_empty_store_refuses_with_52100_while_a_version_exists_and_a_same_version_race_keeps_one",
            dispatch_prefix + "AssistantMemory_Down_allows_an_empty_store_and_refuses_with_52210_while_an_entry_exists",
            dispatch_prefix + "AssistantMemory_entries_stay_with_their_owner_and_company_and_each_overseer_view_is_one_saved_row_in_real_SQL",
            dispatch_prefix + "AssistantMemory_distinct_key_concurrent_creates_cannot_exceed_200_active_entries_in_real_SQL",
            dispatch_prefix + "AssistantMemory_expired_revision_and_concurrent_create_share_the_200_entry_limit_in_real_SQL",
            dispatch_prefix + "AssistantMemory_failed_save_rolls_back_the_quota_reservation_and_receipt_in_real_SQL",
            dispatch_prefix + "AssistantMemory_late_permission_revocation_rolls_back_close_and_receipt_before_native_commit",
            dispatch_prefix + "Collaboration_AI_note_restart_reads_only_exact_original_receipt_and_rechecks_current_authority",
            dispatch_prefix + "Collaboration_AI_personal_completion_preserves_CAS_and_original_effect_receipts_after_restart",
            dispatch_prefix + "Collaboration_Down_allows_an_empty_store_and_refuses_with_52090_while_a_note_exists",
            dispatch_prefix + "Collaboration_WP9_Down_passes_with_only_first_five_kind_notes_and_refuses_with_52170_while_a_new_kind_note_or_a_read_exists",
            dispatch_prefix + "Collaboration_YOL_D42_Down_passes_with_other_kind_notes_and_refuses_with_52171_while_a_goods_receipt_note_exists",
            dispatch_prefix + "Collaboration_checks_dedup_key_and_one_step_task_state_refuse_bad_rows_in_real_SQL",
            dispatch_prefix + "Collaboration_note_mention_notification_and_attempt_are_one_save_and_a_same_key_race_leaves_one_note",
            dispatch_prefix + "Cost_kind_check_refuses_missing_unknown_and_other_notification_kind_annotations_on_real_sql",
            dispatch_prefix + "Delegation_SQL_checks_refuse_self_and_invalid_periods_and_Down_refuses_52120_without_losing_history",
            dispatch_prefix + "Delegation_persona_facts_use_the_actual_Identity_SQL_query_and_keep_the_managers_scope_separate",
            dispatch_prefix + "Inbox_event_Down_allows_an_empty_store_and_racing_readers_record_one_arrival_per_cycle_on_real_sql",
            dispatch_prefix + "Late_delegation_authority_loss_rolls_back_the_record_receipt_and_the_real_Audit_owner_batch",
            dispatch_prefix + "Racing_overlapping_delegations_leave_one_record_one_attempt_and_one_owned_audit_then_restart_replays_it",
            dispatch_prefix + "Stale_cost_event_is_one_preparer_digest_notification_and_one_inbox_receipt_on_replay",
            dispatch_prefix + "The_WP2_migration_moves_old_notifications_with_their_ids_and_passivations_and_Down_then_refuses",
            dispatch_prefix + "Wrapped_1205_after_native_save_aborts_delegation_attempt_and_owned_audit_then_same_key_retries_once",
        }
        # Outbox recovery (AG-064): a stopped, poisoned or undeclared event and its authorized requeue.
        required |= {
            dispatch_prefix + "Recovery_a_delivery_poisoned_before_positions_were_recorded_is_found_and_delivered_once_in_real_SQL",
            dispatch_prefix + "Recovery_a_failing_consumer_is_retried_after_the_wait_and_holds_the_later_events_in_order_in_real_SQL",
            dispatch_prefix + "Recovery_a_poisoned_event_releases_the_queue_and_its_effect_stays_missing_after_the_consumer_heals_in_real_SQL",
            dispatch_prefix + "Recovery_a_retry_needs_the_permission_and_a_reason_keeps_every_attempt_in_the_history_and_repeats_nothing_in_real_SQL",
            dispatch_prefix + "Recovery_an_authorized_requeue_produces_the_missing_effect_once_and_records_who_and_why_in_real_SQL",
            dispatch_prefix + "Recovery_an_event_the_written_list_let_pass_has_no_way_back_in_real_SQL",
            dispatch_prefix + "Recovery_an_event_without_a_consumer_waits_counted_and_is_processed_once_when_its_consumer_is_connected_in_real_SQL",
            dispatch_prefix + "Recovery_an_interruption_after_the_effect_redelivers_the_event_and_leaves_one_effect_in_real_SQL",
            dispatch_prefix + "Recovery_an_undeclared_event_stops_its_source_is_listed_and_is_processed_once_when_its_consumer_is_connected_in_real_SQL",
            dispatch_prefix + "Recovery_one_companys_failure_does_not_stop_another_and_a_foreign_event_is_never_delivered_in_real_SQL",
            dispatch_prefix + "Recovery_the_requeue_columns_refuse_a_bad_state_and_their_migration_Down_refuses_while_they_are_used_in_real_SQL",
            dispatch_prefix + "Recovery_the_same_event_published_twice_reaches_the_consumer_once_even_after_a_restart_in_real_SQL",
        }
        self.assertEqual(required, set(VERIFIER.BROAD_INVENTORY["work"]))
        for omitted in required:
            with self.subTest(omitted=omitted):
                with self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_broad_discovery("\n".join(
                        name for name in VERIFIER.BROAD_EXPECTED_TESTS if name != omitted
                    ))

        work_path = self.root / "work.txt"
        work_source = work_path.read_text(encoding="utf-8")
        work_path.unlink()
        self._rejects("missing \\['work.txt'\\]")
        work_path.write_text(work_source, encoding="utf-8")
        self._append(
            "platform",
            VERIFIER.TEST_NAMESPACE + "WorkZzzSqlServerRelationalAcceptanceTests.Misplaced",
        )
        self._rejects("belongs in work.txt")

    def test_a_name_repeated_in_one_file_is_rejected(self) -> None:
        last = sorted(VERIFIER.BROAD_INVENTORY["sales"])[-1]
        self._append("sales", last)
        self._rejects("out of order|repeats")

    def test_an_unsorted_file_is_rejected(self) -> None:
        self._append(
            "sales",
            VERIFIER.TEST_NAMESPACE + "SalesAaaSqlServerRelationalAcceptanceTests.Early",
        )
        self._rejects("out of order")

    def test_malformed_lines_are_rejected(self) -> None:
        name = VERIFIER.TEST_NAMESPACE + "SalesZzzSqlServerRelationalAcceptanceTests.Case"
        for line, pattern in (
            ("not a test name", "malformed"),
            ("GoymenERP.Api.IntegrationTests.SalesZzzOtherTests.Case", "malformed"),
            (name + " x2  # single spaces", "malformed"),
            (name + "  x2", "malformed"),
            (name + "  x2  #", "malformed"),
            (name + "  # a comment without a count", "malformed"),
            (name + "  x1  # one run needs no count", "x1"),
            (name + "  x0  # never runs", "x0"),
            (name + " ", "trailing"),
            ("\t" + name, "tab"),
        ):
            with self.subTest(line=line):
                self.tearDown()
                self.setUp()
                self._append("sales", line)
                self._rejects(pattern)

    def test_a_multi_execution_line_with_its_reason_is_accepted(self) -> None:
        name = VERIFIER.TEST_NAMESPACE + "SalesZzzSqlServerRelationalAcceptanceTests.Case"
        self._append("sales", name + "  x3  # MemberData Rows: 3 rows")
        self.assertEqual(3, VERIFIER.load_broad_inventory(self.root)["sales"][name])

    def test_unknown_missing_and_empty_files_are_rejected(self) -> None:
        (self.root / "shipping.txt").write_text("", encoding="utf-8")
        self._rejects("Unknown \\['shipping.txt'\\]")
        (self.root / "shipping.txt").unlink()
        (self.root / "identity.txt").unlink()
        self._rejects("missing \\['identity.txt'\\]")
        (self.root / "identity.txt").write_text("# comments only\n\n", encoding="utf-8")
        self._rejects("names no test")

    def test_a_broken_checked_in_inventory_fails_the_broad_run_before_any_dotnet_call(self) -> None:
        with (
            mock.patch.object(VERIFIER, "BROAD_INVENTORY_ERROR", RuntimeError("inventory broken")),
            mock.patch.object(VERIFIER, "run_checked") as run_checked,
            mock.patch.object(sys, "argv", [str(MODULE_PATH), "--broad"]),
            mock.patch.dict(
                "os.environ",
                {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "test-only"},
                clear=False,
            ),
        ):
            with self.assertRaisesRegex(RuntimeError, "inventory broken"):
                VERIFIER.main()
        run_checked.assert_not_called()


class BroadTrxResultTests(unittest.TestCase):
    """The TRX must hold exactly the declared executions per test, all passed."""

    def _report(self, contents: str) -> list[str]:
        with tempfile.TemporaryDirectory(prefix="goymen-rcsi-verifier-unit-") as directory:
            path = Path(directory) / "results.trx"
            path.write_text(contents, encoding="utf-8")
            return VERIFIER.verify_broad_trx_results(path, VERIFIER.BROAD_EXPECTED_TESTS)

    def test_exact_executions_report_one_line_per_module(self) -> None:
        report = self._report(broad_trx(VERIFIER.BROAD_EXECUTIONS))
        self.assertEqual(
            [f"SQLSERVER_RELATIONAL_ACCEPTANCE module={module} " for module in VERIFIER.INVENTORY_MODULES],
            [line.split("tests=", 1)[0] for line in report],
        )

    def test_a_missing_or_extra_theory_row_is_rejected(self) -> None:
        multi = next(name for name, count in VERIFIER.BROAD_EXECUTIONS.items() if count > 1)
        for delta in (-1, 1):
            with self.subTest(delta=delta):
                executions = dict(VERIFIER.BROAD_EXECUTIONS)
                executions[multi] += delta
                with self.assertRaisesRegex(RuntimeError, "per test"):
                    self._report(broad_trx(executions))

    def test_a_test_outside_the_inventory_is_rejected(self) -> None:
        executions = dict(VERIFIER.BROAD_EXECUTIONS)
        executions[VERIFIER.TEST_NAMESPACE + "ExtraSqlServerRelationalAcceptanceTests.Case"] = 1
        with self.assertRaisesRegex(RuntimeError, "per test"):
            self._report(broad_trx(executions))

    def test_a_result_that_did_not_pass_is_rejected(self) -> None:
        with self.assertRaisesRegex(RuntimeError, "not Passed"):
            self._report(broad_trx(VERIFIER.BROAD_EXECUTIONS, outcome="NotExecuted"))


class ShardedRelationalProofTests(unittest.TestCase):
    SOURCE = "a" * 40
    TESTED = "b" * 40

    def test_rcsi_trx_requires_the_exact_fourteen_names(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "rcsi.trx"
            expected = {name: 1 for name in VERIFIER.EXPECTED_TESTS}
            path.write_text(broad_trx(expected), encoding="utf-8")
            VERIFIER.verify_rcsi_trx_results(path)
            wrong = dict(expected)
            wrong.pop(next(iter(wrong)))
            wrong[VERIFIER.TEST_NAMESPACE + "ExtraSqlServerRelationalAcceptanceTests.Case"] = 1
            path.write_text(broad_trx(wrong), encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "fourteen reviewed"):
                VERIFIER.verify_rcsi_trx_results(path)

    def test_shard_runner_discovers_the_full_catalog_before_its_exact_subset(self) -> None:
        calls: list[tuple[str, ...]] = []
        selected = VERIFIER.broad_shard_executions("A1")
        with tempfile.TemporaryDirectory() as directory:
            proof_path = Path(directory) / "proof-A1.json"

            def fake_run(arguments: list[str], repository_root: Path, **_kwargs: object) -> subprocess.CompletedProcess[str]:
                del repository_root
                calls.append(tuple(arguments))
                if "--list-tests" in arguments:
                    return subprocess.CompletedProcess(
                        arguments, 0, stdout="\n".join(VERIFIER.BROAD_EXPECTED_TESTS), stderr=""
                    )
                if "--results-directory" in arguments:
                    results = Path(arguments[arguments.index("--results-directory") + 1])
                    logger = next(argument for argument in arguments if argument.startswith("trx;LogFileName="))
                    batch = {name.removeprefix("FullyQualifiedName="): selected[name.removeprefix("FullyQualifiedName=")]
                             for name in arguments[arguments.index("--filter") + 1].split("|")}
                    (results / logger.split("=", 1)[1]).write_text(broad_trx(batch), encoding="utf-8")
                return subprocess.CompletedProcess(arguments, 0, stdout="", stderr="")

            with (
                mock.patch.object(VERIFIER, "run_checked", side_effect=fake_run),
                mock.patch.object(VERIFIER, "resolve_proof_path", return_value=proof_path),
                mock.patch.object(sys, "argv", [
                    str(MODULE_PATH), "--shard", "A1", "--proof-output", "proof-A1.json",
                    "--source-head", self.SOURCE, "--tested-commit", self.TESTED,
                ]),
                mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "test-only"}),
                contextlib.redirect_stdout(io.StringIO()),
            ):
                self.assertEqual(0, VERIFIER.main())
            self.assertEqual(2 + 2 * len(VERIFIER.plan_sql_batches(selected)), len(calls))
            self.assertEqual(VERIFIER.BROAD_FILTER, calls[1][calls[1].index("--filter") + 1])
            self.assertEqual(
                "|".join(f"FullyQualifiedName={name}" for name in VERIFIER.plan_sql_batches(selected)[0]),
                calls[3][calls[3].index("--filter") + 1],
            )
            self.assertEqual(
                VERIFIER.expected_shard_proof("A1", self.SOURCE, self.TESTED),
                json.loads(proof_path.read_text(encoding="utf-8")),
            )

    def test_partition_is_disjoint_complete_and_preserves_every_execution(self) -> None:
        covered: dict[str, int] = {}
        for shard in VERIFIER.SHARD_MODULES:
            selected = VERIFIER.shard_executions(shard)
            self.assertTrue(selected)
            self.assertFalse(set(covered) & set(selected))
            covered.update(selected)
        self.assertEqual(VERIFIER.BROAD_EXECUTIONS, covered)
        self.assertEqual(VERIFIER.BROAD_DISCOVERY_COUNT, len(covered))
        self.assertEqual(VERIFIER.BROAD_EXECUTION_COUNT, sum(covered.values()))
        invalid = dict(VERIFIER.SHARD_MODULES)
        invalid["C"] = invalid["C"] + ("inventory",)
        with mock.patch.object(VERIFIER, "SHARD_MODULES", invalid):
            with self.assertRaisesRegex(RuntimeError, "partition"):
                VERIFIER.shard_executions("A")

    def test_broad_parts_split_each_group_evenly_and_partition_the_broad_inventory(self) -> None:
        # 1 December 2026: nine broad jobs; 13 December 2026: group A in three parts, ten broad jobs.
        # The A/B/C groups and the regression gate are unchanged.
        self.assertEqual({"A": 3, "B": 4, "C": 3}, VERIFIER.BROAD_SHARD_PARTS)
        self.assertEqual(("A1", "A2", "A3", "B1", "B2", "B3", "B4", "C1", "C2", "C3"), tuple(VERIFIER.BROAD_SHARDS))
        covered: dict[str, int] = {}
        for group in VERIFIER.SHARD_MODULES:
            parts = [VERIFIER.broad_shard_executions(name) for name, (owner, _, _) in VERIFIER.BROAD_SHARDS.items()
                     if owner == group]
            self.assertEqual(VERIFIER.BROAD_SHARD_PARTS[group], len(parts))
            self.assertLessEqual(max(map(len, parts)) - min(map(len, parts)), 1)
            joined: dict[str, int] = {}
            for part in parts:
                self.assertTrue(part)
                self.assertFalse(set(joined) & set(part))
                joined.update(part)
            self.assertEqual(VERIFIER.shard_executions(group), joined)
            for module in VERIFIER.SHARD_MODULES[group]:
                sizes = [sum(1 for name in part if VERIFIER.module_of(name) == module) for part in parts]
                self.assertLessEqual(max(sizes) - min(sizes), 1, module)
            covered.update(joined)
        self.assertEqual(VERIFIER.BROAD_EXECUTIONS, covered)
        for name in ("A", "A4", "D1", "A0", ""):
            with self.subTest(name=name), self.assertRaisesRegex(RuntimeError, "Unknown relational broad shard"):
                VERIFIER.broad_shard_executions(name)
        for invalid in ({"A": 2, "B": 4}, {"A": 2, "B": 4, "C": 0}, {"A": 2, "B": 4, "C": 10},
                        {"A": 2, "B": 4, "C": True}, {"A": 2, "B": 4, "C": 3, "D": 1}):
            with self.subTest(parts=invalid), mock.patch.object(VERIFIER, "BROAD_SHARD_PARTS", invalid):
                with self.assertRaisesRegex(RuntimeError, "bounded broad part count"):
                    VERIFIER.broad_shard_executions("A1")

    def test_shard_trx_refuses_missing_extra_theory_and_nonpassed_results(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "shard.trx"
            expected = VERIFIER.broad_shard_executions("C1")
            path.write_text(broad_trx(expected), encoding="utf-8")
            VERIFIER.verify_shard_trx_results(path, "C1")
            multi = next(name for name, count in expected.items() if count > 1)
            for delta in (-1, 1):
                broken = dict(expected)
                broken[multi] += delta
                path.write_text(broad_trx(broken), encoding="utf-8")
                with self.subTest(delta=delta), self.assertRaisesRegex(RuntimeError, "exact"):
                    VERIFIER.verify_shard_trx_results(path, "C1")
            missing = dict(expected)
            missing.pop(next(iter(missing)))
            path.write_text(broad_trx(missing), encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "exact"):
                VERIFIER.verify_shard_trx_results(path, "C1")
            path.write_text(broad_trx(expected, outcome="NotExecuted"), encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "not Passed"):
                VERIFIER.verify_shard_trx_results(path, "C1")

    def test_aggregate_requires_exact_proofs_and_successful_workers(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for shard in VERIFIER.BROAD_SHARDS:
                artifact = root / f"ci-relational-shard-proof-{shard}"
                artifact.mkdir()
                (artifact / f"proof-{shard}.json").write_text(
                    json.dumps(VERIFIER.expected_shard_proof(shard, self.SOURCE, self.TESTED)),
                    encoding="utf-8",
                )
            def verify() -> None:
                VERIFIER.verify_aggregate_proofs(root, self.SOURCE, self.TESTED, "success", "success")
            verify()
            for result in ("failure", "cancelled", "skipped", ""):
                with self.subTest(result=result), self.assertRaisesRegex(RuntimeError, "succeed"):
                    VERIFIER.verify_aggregate_proofs(root, self.SOURCE, self.TESTED, result, "success")
            with self.assertRaisesRegex(RuntimeError, "succeed"):
                VERIFIER.verify_aggregate_proofs(root, self.SOURCE, self.TESTED, "success", "failure")
            with self.assertRaisesRegex(RuntimeError, "source"):
                VERIFIER.verify_aggregate_proofs(root, "c" * 40, self.TESTED, "success", "success")
            with self.assertRaisesRegex(RuntimeError, "source"):
                VERIFIER.verify_aggregate_proofs(root, self.SOURCE, "c" * 40, "success", "success")
            path = root / "ci-relational-shard-proof-A1" / "proof-A1.json"
            valid = path.read_text(encoding="utf-8")
            proof = json.loads(valid)
            for field in ("catalogHash", "executionMapHash", "executionCount", "testCount"):
                broken = dict(proof)
                broken[field] = "0" * 64 if field.endswith("Hash") else 0
                path.write_text(json.dumps(broken), encoding="utf-8")
                with self.subTest(field=field), self.assertRaisesRegex(RuntimeError, "inventory"):
                    verify()
            path.write_text(valid, encoding="utf-8")
            (root / "ci-relational-shard-proof-B1" / "proof-B1.json").unlink()
            with self.assertRaisesRegex(RuntimeError, "missing"):
                verify()
            (root / "ci-relational-shard-proof-B1" / "proof-B1.json").write_text(
                json.dumps(VERIFIER.expected_shard_proof("B1", self.SOURCE, self.TESTED)), encoding="utf-8"
            )
            # A group's old single-shard proof (pre-split) is never accepted in place of its parts.
            (root / "ci-relational-shard-proof-B").mkdir()
            with self.assertRaisesRegex(RuntimeError, "unknown"):
                verify()
            (root / "ci-relational-shard-proof-B").rmdir()
            (root / "ci-relational-shard-proof-extra").mkdir()
            with self.assertRaisesRegex(RuntimeError, "unknown"):
                verify()
            (root / "ci-relational-shard-proof-extra").rmdir()
            path.write_text(valid[:-1] + ',"shard":"A1"}', encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "repeats"):
                verify()

class RegressionShardTests(unittest.TestCase):
    SOURCE = "a" * 40
    TESTED = "b" * 40

    def manifest(self) -> dict:
        return json.loads((VERIFIER.INVENTORY_DIRECTORY / VERIFIER.REGRESSION_MANIFEST_NAME).read_text(encoding="utf-8"))

    def test_current_selection_keeps_every_old_failure_and_native_fixture_with_current_counts(self) -> None:
        manifest = self.manifest()
        previous = set(manifest["previousFailureFqns"])
        self.assertEqual(278, len(previous))
        self.assertIn(VERIFIER.TEST_NAMESPACE + "SalesContractSqlServerRelationalAcceptanceTests."
                      "Owned_contract_postsave_and_precommit_authority_loss_or_cancel_rolls_back_then_same_key_decides_once", previous)
        union = {}
        for shard, count in (("A", 151), ("B", 78), ("C", 114)):
            selected, _ = VERIFIER.regression_executions(shard)
            self.assertEqual(count, len(selected))
            self.assertFalse(set(union) & set(selected))
            self.assertTrue(set(selected).issubset(VERIFIER.shard_executions(shard)))
            union.update(selected)
        self.assertEqual(previous | {x["testFqn"] for x in manifest["supplementalRegressions"]}, set(union))
        self.assertEqual({name: VERIFIER.BROAD_EXECUTIONS[name] for name in union}, union)
        self.assertEqual(4, union[VERIFIER.TEST_NAMESPACE + "CounterpartyGroupCompanyLinkSqlServerRelationalAcceptanceTests."
                                 "Group_company_link_requires_one_native_permission_image_and_fences_save_audit_commit_without_duplicate_effects"])

    def test_regression_uses_current_theory_counts_and_rejects_inventory_drift(self) -> None:
        name = self.manifest()["previousFailureFqns"][0]
        shard = next(s for s in VERIFIER.SHARD_MODULES if name in VERIFIER.shard_executions(s))
        changed = {module: dict(tests) for module, tests in VERIFIER.BROAD_INVENTORY.items()}
        changed[VERIFIER.module_of(name)][name] = 3
        executions = dict(VERIFIER.BROAD_EXECUTIONS); executions[name] = 3
        with mock.patch.object(VERIFIER, "BROAD_INVENTORY", changed), mock.patch.object(VERIFIER, "BROAD_EXECUTIONS", executions):
            selected, _ = VERIFIER.regression_executions(shard)
            self.assertEqual(3, selected[name])
            with tempfile.TemporaryDirectory() as directory:
                trx = Path(directory) / "regression.trx"
                selected[name] = 2
                trx.write_text(broad_trx(selected), encoding="utf-8")
                with self.assertRaisesRegex(RuntimeError, "counter|inventory|total|execution|exact"):
                    VERIFIER.verify_sql_batch_trx(trx, VERIFIER.regression_executions(shard)[0], set())
        executions.pop(name)
        with mock.patch.object(VERIFIER, "BROAD_EXECUTIONS", executions):
            with self.assertRaisesRegex(RuntimeError, "current full inventory"):
                VERIFIER.regression_executions(shard)

    def test_missing_unknown_duplicate_or_unbound_manifest_entries_are_rejected(self) -> None:
        mutations = [
            lambda d: d["previousFailureFqns"].pop(),
            lambda d: d["previousFailureFqns"].append(d["previousFailureFqns"][0]),
            lambda d: d.update(previousRunId="different"),
            lambda d: d.update(previousSourceHead="c" * 40),
            lambda d: d.update(schemaVersion=True),
            lambda d: d.update(unknown=[]),
            lambda d: d["supplementalRegressions"].pop(),
            lambda d: d["supplementalRegressions"][0].update(testFqn=VERIFIER.TEST_NAMESPACE + "UnknownSqlServerRelationalAcceptanceTests.Missing"),
            lambda d: d["supplementalRegressions"][0].update(fixturePath="../outside.cs"),
            lambda d: d["supplementalRegressions"][0].update(fixturePath="tests/GoymenERP.Api.IntegrationTests/Absent.cs"),
            lambda d: d["supplementalRegressions"][0].update(reason="skip_failure"),
        ]
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / VERIFIER.REGRESSION_MANIFEST_NAME
            for mutate in mutations:
                data = self.manifest(); mutate(data)
                path.write_text(json.dumps(data), encoding="utf-8")
                with self.subTest(mutate=mutate), mock.patch.object(VERIFIER, "INVENTORY_DIRECTORY", Path(directory)):
                    with self.assertRaises(RuntimeError): VERIFIER.regression_executions("A")
            path.write_text('{"schemaVersion":1,"schemaVersion":1}', encoding="utf-8")
            with mock.patch.object(VERIFIER, "INVENTORY_DIRECTORY", Path(directory)):
                with self.assertRaisesRegex(RuntimeError, "repeats"): VERIFIER.regression_executions("A")
            path.unlink()
            with mock.patch.object(VERIFIER, "INVENTORY_DIRECTORY", Path(directory)):
                with self.assertRaises(RuntimeError): VERIFIER.regression_executions("A")

    def test_regression_receipt_never_matches_a_full_shard_proof(self) -> None:
        for shard in VERIFIER.SHARD_MODULES:
            receipt = VERIFIER.expected_regression_receipt(shard, self.SOURCE, self.TESTED)
            self.assertEqual("sql-regression-only", receipt["evidenceKind"])
            self.assertFalse(receipt["fullShardAcceptance"])
            for part in (name for name, (owner, _, _) in VERIFIER.BROAD_SHARDS.items() if owner == shard):
                self.assertNotEqual(VERIFIER.expected_shard_proof(part, self.SOURCE, self.TESTED), receipt)
        for source, tested in (("bad", self.TESTED), (self.SOURCE, "BAD")):
            with self.assertRaises(RuntimeError): VERIFIER.expected_regression_receipt("A", source, tested)
        with self.assertRaisesRegex(RuntimeError, "distinct"):
            VERIFIER.resolve_regression_path(REPOSITORY_ROOT, Path("proof-A.json"), "A")
        with self.assertRaisesRegex(RuntimeError, "inside"):
            VERIFIER.resolve_regression_path(REPOSITORY_ROOT, Path("../regression-A.json"), "A")
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for shard in VERIFIER.BROAD_SHARDS:
                artifact = root / f"ci-relational-shard-proof-{shard}"; artifact.mkdir()
                proof = (VERIFIER.expected_regression_receipt("A", self.SOURCE, self.TESTED) if shard == "A1"
                         else VERIFIER.expected_shard_proof(shard, self.SOURCE, self.TESTED))
                (artifact / f"proof-{shard}.json").write_text(json.dumps(proof), encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "exact source and inventory"):
                VERIFIER.verify_aggregate_proofs(root, self.SOURCE, self.TESTED, "success", "success")

    def test_regression_main_has_full_discovery_exact_batches_and_only_diagnostic_receipt(self) -> None:
        selected, _ = VERIFIER.regression_executions("A")
        calls = []
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); receipt = root / "regression-A.json"; trx = root / "regression-A.trx"
            def run(arguments, _root, **kwargs):
                calls.append((arguments, kwargs))
                if "--list-tests" in arguments:
                    self.assertEqual(VERIFIER.BROAD_FILTER, arguments[arguments.index("--filter") + 1])
                    return subprocess.CompletedProcess(arguments, 0, stdout="\n".join(VERIFIER.BROAD_EXPECTED_TESTS), stderr="")
                if "--results-directory" in arguments:
                    self.assertIn("execution_deadline", kwargs)
                    batch = {name.removeprefix("FullyQualifiedName="): selected[name.removeprefix("FullyQualifiedName=")]
                             for name in arguments[arguments.index("--filter") + 1].split("|")}
                    logger = next(arg for arg in arguments if arg.startswith("trx;LogFileName="))
                    (root / logger.split("=", 1)[1]).write_text(broad_trx(batch), encoding="utf-8")
                return subprocess.CompletedProcess(arguments, 0, stdout="", stderr="")
            with (mock.patch.object(VERIFIER, "run_checked", side_effect=run),
                  mock.patch.object(VERIFIER, "resolve_regression_path", return_value=receipt),
                  mock.patch.object(VERIFIER, "resolve_trx_path", return_value=trx),
                  mock.patch.object(VERIFIER, "expected_shard_proof", side_effect=AssertionError("must not produce acceptance proof")),
                  mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", "regression-A.json", "--trx-output", "regression-A.trx", "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                  mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"}),
                  contextlib.redirect_stdout(io.StringIO()) as output):
                self.assertEqual(0, VERIFIER.main())
            self.assertEqual(VERIFIER.expected_regression_receipt("A", self.SOURCE, self.TESTED), json.loads(receipt.read_text()))
            self.assertIn("SQLSERVER_REGRESSION_SHARD_A: PASS", output.getvalue())
            self.assertNotIn("SQLSERVER_RELATIONAL_ACCEPTANCE: PASS", output.getvalue())
            self.assertFalse(list(root.glob("proof-*.json")))
            representatives = VERIFIER.regression_representative_executions("A", selected)
            self.assertEqual(2 + 2 * (len(VERIFIER.plan_sql_batches(selected))
                                     + len(VERIFIER.plan_sql_batches(representatives))), len(calls))
            native = [(arguments, kwargs) for arguments, kwargs in calls if "--results-directory" in arguments]
            representative_native = [(arguments, kwargs) for arguments, kwargs in native
                                     if ".representative.batch-" in next(arg for arg in arguments if arg.startswith("trx;"))]
            self.assertEqual(set(representatives), {
                name.removeprefix("FullyQualifiedName=") for arguments, _ in representative_native
                for name in arguments[arguments.index("--filter") + 1].split("|")})
            self.assertEqual(set(selected), {
                name.removeprefix("FullyQualifiedName=") for arguments, _ in native[len(representative_native):]
                for name in arguments[arguments.index("--filter") + 1].split("|")})
            self.assertEqual(1, len({kwargs["execution_deadline"] for _, kwargs in native}))

    def test_representative_only_main_is_incomplete_and_never_writes_a_receipt(self) -> None:
        for shard in VERIFIER.SHARD_MODULES:
            selected, _ = VERIFIER.regression_executions(shard)
            representatives = VERIFIER.regression_representative_executions(shard, selected)
            with self.subTest(shard=shard), tempfile.TemporaryDirectory() as directory:
                root = Path(directory); receipt = root / f"regression-{shard}.json"
                receipt.write_text("stale-PASS")
                trx = root / f"regression-{shard}.trx"
                native_batches = []
                def run(arguments, _root, **kwargs):
                    if "--list-tests" in arguments:
                        self.assertEqual(VERIFIER.BROAD_FILTER, arguments[arguments.index("--filter") + 1])
                        return subprocess.CompletedProcess(arguments, 0, stdout="\n".join(VERIFIER.BROAD_EXPECTED_TESTS), stderr="")
                    if "--results-directory" in arguments:
                        names = [name.removeprefix("FullyQualifiedName=")
                                 for name in arguments[arguments.index("--filter") + 1].split("|")]
                        batch = {name: representatives[name] for name in names}
                        native_batches.append(batch)
                        logger = next(arg for arg in arguments if arg.startswith("trx;LogFileName="))
                        (root / logger.split("=", 1)[1]).write_text(broad_trx(batch), encoding="utf-8")
                    return subprocess.CompletedProcess(arguments, 0, stdout="", stderr="")
                with (mock.patch.object(VERIFIER, "resolve_regression_path", return_value=receipt),
                      mock.patch.object(VERIFIER, "resolve_trx_path", return_value=trx),
                      mock.patch.object(VERIFIER, "run_checked", side_effect=run),
                      mock.patch.object(VERIFIER, "run_sql_batches", wraps=VERIFIER.run_sql_batches) as batcher,
                      mock.patch.object(VERIFIER, "expected_regression_receipt", wraps=VERIFIER.expected_regression_receipt) as source,
                      mock.patch.object(VERIFIER, "expected_shard_proof", side_effect=AssertionError("must not produce acceptance proof")),
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", shard, "--representative-only", "--regression-output", receipt.name, "--trx-output", trx.name, "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                      mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"}),
                      contextlib.redirect_stdout(io.StringIO()) as output):
                    self.assertEqual(2, VERIFIER.main())
                    self.assertEqual(2, source.call_count)
                    batcher.assert_called_once()
                    self.assertEqual((REPOSITORY_ROOT, trx.with_name(f"{trx.stem}.representative.trx"), representatives), batcher.call_args.args)
                    self.assertIn("execution_deadline", batcher.call_args.kwargs)
                    self.assertEqual(representatives, {name: count for batch in native_batches for name, count in batch.items()})
                self.assertIn("representative=PASS fullRegression=NOT_RUN", output.getvalue())
                self.assertNotIn(": PASS", output.getvalue())
                self.assertNotIn("fullRegression=RUNNING", output.getvalue())
                self.assertFalse(receipt.exists())
                self.assertFalse(list(root.glob("*.tmp")))
                self.assertFalse(list(root.glob("proof-*.json")))

    def test_representative_only_failure_is_not_incomplete_success(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            trx = Path(directory) / "regression-A.trx"
            expected, _ = VERIFIER.regression_executions("A")
            with (mock.patch.object(VERIFIER, "run_sql_batches", side_effect=VERIFIER.NativeTestFailure(1)) as batcher,
                  contextlib.redirect_stdout(io.StringIO()) as output):
                with self.assertRaises(VERIFIER.NativeTestFailure):
                    VERIFIER.run_regression_batches(REPOSITORY_ROOT, trx, expected, "A", representative_only=True)
                batcher.assert_called_once()
            self.assertIn("representative=FAIL fullRegression=NOT_RUN", output.getvalue())
            self.assertNotIn("representative=PASS", output.getvalue())

    def test_representative_only_rejects_non_regression_modes_before_execution(self) -> None:
        for mode in (["--broad"], ["--rcsi"], ["--shard", "A1"], ["--aggregate"]):
            with (self.subTest(mode=mode),
                  mock.patch.object(sys, "argv", ["verifier", *mode, "--representative-only"]),
                  mock.patch.object(VERIFIER, "run_checked") as runner):
                with self.assertRaisesRegex(RuntimeError, "requires regression-shard"):
                    VERIFIER.main()
                runner.assert_not_called()

    def test_representative_only_preserves_discovery_source_and_failure_guards(self) -> None:
        expected, _ = VERIFIER.regression_executions("A")
        representatives = VERIFIER.regression_representative_executions("A", expected)
        receipt_data = VERIFIER.expected_regression_receipt("A", self.SOURCE, self.TESTED)
        for failure in ("discovery", "source", "native"):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as directory:
                receipt = Path(directory) / "regression-A.json"; receipt.write_text("stale-PASS")
                with (mock.patch.object(VERIFIER, "resolve_regression_path", return_value=receipt),
                      mock.patch.object(VERIFIER, "resolve_trx_path", return_value=Path(directory) / "regression-A.trx"),
                      mock.patch.object(VERIFIER, "run_checked", return_value=subprocess.CompletedProcess([], 0, stdout="" if failure == "discovery" else "\n".join(VERIFIER.BROAD_EXPECTED_TESTS), stderr="")),
                      mock.patch.object(VERIFIER, "expected_regression_receipt", side_effect=[receipt_data, {} if failure == "source" else receipt_data]),
                      mock.patch.object(VERIFIER, "run_sql_batches", side_effect=VERIFIER.NativeTestFailure(1) if failure == "native" else None, return_value=representatives) as batcher,
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--representative-only", "--regression-output", receipt.name, "--trx-output", "regression-A.trx", "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                      mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"}),
                      contextlib.redirect_stdout(io.StringIO()) as output):
                    # These remain failures handled by the unchanged CLI exit-1 path,
                    # rather than the successful-but-incomplete diagnostic exit 2.
                    with self.assertRaises(RuntimeError): VERIFIER.main()
                    self.assertEqual(0 if failure == "discovery" else 1, batcher.call_count)
                self.assertFalse(receipt.exists())
                self.assertNotIn(": PASS", output.getvalue())
                self.assertNotIn("fullRegression=RUNNING", output.getvalue())

    def test_invalid_manifest_or_commit_clears_only_the_bounded_old_receipt(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); receipt = root / "regression-A.json"
            sibling = root / "regression-B.json"; sibling.write_text("other-shard")
            manifest = root / VERIFIER.REGRESSION_MANIFEST_NAME
            cases = (("missing", self.SOURCE, self.TESTED), ("corrupt", self.SOURCE, self.TESTED),
                     ("valid", "bad-head", self.TESTED), ("valid", self.SOURCE, "bad-tested"))
            for content, source, tested in cases:
                if content == "missing": manifest.unlink(missing_ok=True)
                else: manifest.write_text("{" if content == "corrupt" else json.dumps(self.manifest()), encoding="utf-8")
                receipt.write_text("stale-PASS")
                with (self.subTest(content=content, source=source, tested=tested),
                      mock.patch.object(VERIFIER, "INVENTORY_DIRECTORY", root),
                      mock.patch.object(VERIFIER, "resolve_regression_path", return_value=receipt),
                      mock.patch.object(VERIFIER, "run_checked") as runner,
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", "regression-A.json", "--trx-output", "regression-A.trx", "--source-head", source, "--tested-commit", tested]),
                      mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"})):
                    with self.assertRaises(RuntimeError): VERIFIER.main()
                    self.assertFalse(receipt.exists()); runner.assert_not_called()
                    self.assertEqual("other-shard", sibling.read_text())

    def test_invalid_output_cannot_clear_existing_files(self) -> None:
        with tempfile.TemporaryDirectory() as directory, tempfile.TemporaryDirectory(dir=REPOSITORY_ROOT) as inside_directory:
            root = Path(directory); outside = root / "regression-A.json"
            inside = Path(inside_directory)
            wrong_name = inside / "proof-A.json"; other_shard = inside / "regression-B.json"
            for target in (outside, wrong_name, other_shard): target.write_text("preserved-PASS")
            for target in (outside, wrong_name, other_shard):
                with (self.subTest(target=target),
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", str(target), "--trx-output", "regression-A.trx", "--source-head", "bad-head", "--tested-commit", self.TESTED]),
                      mock.patch.object(VERIFIER, "run_checked") as runner,
                      mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"})):
                    with self.assertRaises(RuntimeError): VERIFIER.main()
                    self.assertEqual("preserved-PASS", target.read_text()); runner.assert_not_called()
            # A wrong basename inside the allowed root is rejected independently of containment.
            with self.assertRaisesRegex(RuntimeError, "distinct"):
                VERIFIER.resolve_regression_path(inside, Path("proof-A.json"), "A")
            self.assertEqual("preserved-PASS", wrong_name.read_text())

    def test_missing_sql_environment_clears_bounded_receipt_before_source_validation(self) -> None:
        with tempfile.TemporaryDirectory(dir=REPOSITORY_ROOT) as directory:
            receipt = Path(directory) / "regression-A.json"; receipt.write_text("stale-PASS")
            sibling = Path(directory) / "regression-B.json"; sibling.write_text("other-shard")
            with (mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", str(receipt), "--trx-output", "regression-A.trx", "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                  mock.patch.dict("os.environ", {}, clear=True),
                  mock.patch.object(VERIFIER, "expected_regression_receipt") as source,
                  mock.patch.object(VERIFIER, "run_checked") as runner):
                with self.assertRaisesRegex(RuntimeError, "must be injected"): VERIFIER.main()
                self.assertFalse(receipt.exists()); self.assertEqual("other-shard", sibling.read_text())
                source.assert_not_called(); runner.assert_not_called()

    def test_missing_sql_environment_never_clears_an_invalid_or_outside_output(self) -> None:
        with tempfile.TemporaryDirectory() as outside_directory, tempfile.TemporaryDirectory(dir=REPOSITORY_ROOT) as inside_directory:
            outside = Path(outside_directory) / "regression-A.json"
            wrong_name = Path(inside_directory) / "proof-A.json"
            other_shard = Path(inside_directory) / "regression-B.json"
            for target in (outside, wrong_name, other_shard):
                target.write_text("preserved-PASS")
                with (self.subTest(target=target),
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", str(target), "--trx-output", "regression-A.trx", "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                      mock.patch.dict("os.environ", {}, clear=True),
                      mock.patch.object(VERIFIER, "run_checked") as runner):
                    with self.assertRaisesRegex(RuntimeError, "inside|distinct"): VERIFIER.main()
                    self.assertEqual("preserved-PASS", target.read_text()); runner.assert_not_called()

    def test_failure_clears_old_receipt_and_cannot_write_full_proof_or_pass(self) -> None:
        for failed_phase in ("representative", "full"):
            with self.subTest(failed_phase=failed_phase), tempfile.TemporaryDirectory() as directory:
                receipt = Path(directory) / "regression-A.json"; receipt.write_text("stale")
                with (mock.patch.object(VERIFIER, "resolve_regression_path", return_value=receipt),
                      mock.patch.object(VERIFIER, "resolve_trx_path", return_value=Path(directory) / "regression-A.trx"),
                      mock.patch.object(VERIFIER, "run_checked", return_value=subprocess.CompletedProcess([], 0, stdout="\n".join(VERIFIER.BROAD_EXPECTED_TESTS), stderr="")),
                      mock.patch.object(VERIFIER, "run_sql_batches", side_effect=([{}] if failed_phase == "full" else []) + [VERIFIER.NativeTestFailure(1)]) as batcher,
                      mock.patch.object(sys, "argv", ["verifier", "--regression-shard", "A", "--regression-output", "regression-A.json", "--trx-output", "regression-A.trx", "--source-head", self.SOURCE, "--tested-commit", self.TESTED]),
                      mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"}),
                      contextlib.redirect_stdout(io.StringIO()) as output):
                    with self.assertRaises(VERIFIER.NativeTestFailure): VERIFIER.main()
                    self.assertEqual(2 if failed_phase == "full" else 1, batcher.call_count)
                self.assertFalse(receipt.exists())
                self.assertNotIn("SQLSERVER_REGRESSION_SHARD_A: PASS", output.getvalue())
                if failed_phase == "representative":
                    self.assertIn("representative=FAIL fullRegression=NOT_RUN", output.getvalue())
        for args in (["--regression-shard", "A", "--proof-output", "proof-A.json"],
                     ["--broad", "--regression-output", "regression-A.json"],
                     ["--aggregate", "--regression-output", "regression-A.json"]):
            with mock.patch.object(sys, "argv", ["verifier", *args]), mock.patch.dict("os.environ", {"GOYMEN_ERP_TEST_SQLSERVER_CONNECTION": "synthetic"}):
                with self.assertRaises(RuntimeError): VERIFIER.main()


if __name__ == "__main__":
    unittest.main()
