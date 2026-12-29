# Product planning and implementation / 제품 기획 및 구현

- Read [docs/PRODUCT_SPEC.md](docs/PRODUCT_SPEC.md) before planning, implementing, reviewing or merging Sutty changes. It is the single product/UX specification for Windows and macOS. [docs/README.md](docs/README.md) is the documentation index; [docs/PLANNING_HISTORY.md](docs/PLANNING_HISTORY.md) keeps decision sources.
- Windows and macOS share the same product design, not source/build/runtime dependencies. macOS supports Apple Silicon arm64 only, never Intel. Keep platform code, workflows, tests and release assets independent; do not change the other platform for convenience.
- Before implementing a new policy, confirm the owner's decision. On approval, update the relevant specification section and decision history with date, rationale and issue/PR reference; preserve defaults, exclusions and unresolved details. Do not treat a past issue/PR or merged fix as approval of a new design; a superseded document may not override this specification. Document actual behavior discrepancies and ask before changing approved behavior.
- Work from the owner-approved scope. #286 and #287 are platform review backlogs, not permission to implement all proposals. No extra feature, speculative edge-case framework, large refactor or CI expansion without need and approval. Keep essential protections for data, credentials, host identity and correct session routing.
- PRs must reference the specification section and existing requirement ID where applicable. Implement and test only the affected platform; docs-only changes need no app build. Keep essential checks and existing branch protection; report NOT TESTED and SKIPPED honestly. Owner performs real GUI/field QA. Do not claim validation from merge or issue closure. Do not store whole private conversations or secret/host details in the public docs.
- In new public planning, issues, PRs, reviews and promotional material, describe the behavior and requirements without naming companies, businesses, other products or organization-specific systems. Keep legally required notices and necessary factual interoperability information separately; retain historical records.
- When plans conflict, use the latest explicit owner decision, update docs, and retain historical evidence. If a decision is missing or unclear, mark it pending rather than guessing.

# GUI testing

- Launch a separate test window and keep the process handle returned by the launch. Leave existing applications, windows, and sessions running.
- Scope UI Automation to the test window and verify the window belongs to the test process. For keyboard or mouse input, activate the test window and confirm that it has focus immediately before sending input. If focus cannot be confirmed, skip that input.
- Close only the window or process started by the test. Run MSIX install and upgrade tests in a disposable Windows profile.
