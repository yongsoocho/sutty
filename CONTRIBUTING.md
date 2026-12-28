# Contributing to Sutty / Sutty 기여 가이드

Sutty is one local-first SSH, Telnet and SFTP product for Windows and Apple Silicon macOS. Read [Unified Product Specification](docs/PRODUCT_SPEC.md) and [Documentation index](docs/README.md) before working; [Requirements](docs/REQUIREMENTS.md) tracks stable IDs and evidence. Keep platform implementations independent.

Sutty는 Windows 및 Apple Silicon macOS를 위한 하나의 로컬 SSH·Telnet·SFTP 제품입니다. 먼저 [통합 제품 기획](docs/PRODUCT_SPEC.md)과 [문서 목록](docs/README.md)을 읽고, [요구사항](docs/REQUIREMENTS.md)의 ID와 검증 상태를 참조하세요. 플랫폼 구현은 독립입니다.

## Change flow / 변경 순서

Build one reviewable vertical slice in this order:

1. Define the user problem, boundary, failure state, cancellation, and cleanup behavior.
2. Implement the smallest transport/storage behavior in the affected platform's own project; never share platform runtime code.
3. Add focused normal, failure, cancellation, shutdown, and migration tests.
4. Add the smallest UI that exposes the tested behavior without placeholder controls.
5. Run credential-free checks locally and record any required live-server evidence separately.

하나의 리뷰 가능한 vertical slice를 다음 순서로 만듭니다.

1. 사용자 문제, 범위, 실패 상태, 취소, 정리 동작을 정의합니다.
2. 변경 플랫폼의 독립 프로젝트에서 필요한 최소 전송·저장 동작을 구현합니다.
3. 정상·실패·취소·종료·마이그레이션 테스트를 추가합니다.
4. 검증된 동작을 노출하는 최소 UI만 추가하고 빈 기능은 표시하지 않습니다.
5. 로컬 검사를 실행하고 실제 서버 증거가 필요한 항목은 별도로 기록합니다.

## Before opening a pull request / PR 전 확인

Follow [Unified Product Specification §11](docs/PRODUCT_SPEC.md#11-개발prciqa-원칙--delivery). Use only the affected platform's focused checks, not all scripts below on every PR. Docs-only updates require no application build. The full Windows suite below is retained as an optional manual or release verification reference, not a PR prerequisite. macOS uses its independent build/test instructions. Existing required GitHub checks still apply.

[통합 기획 §11](docs/PRODUCT_SPEC.md#11-개발prciqa-원칙--delivery)을 따른다. 변경 플랫폼의 필요한 핵심 검사만 수행한다. 문서 전용은 앱 빌드 불필요. 아래 전체 Windows 검사는 필요 시 수동/배포 검증용이며 모든 PR의 필수 실행 목록이 아니다. macOS는 독립 빌드/테스트 절차를 사용한다. 기존 GitHub 필수 검사는 유지한다.

```powershell
.\tests\product-scope\Assert-ProductScope.Tests.ps1
.\tests\release-metadata\Assert-ReleaseMetadata.Tests.ps1
.\tests\release-candidate\Assert-AlphaCandidate.Tests.ps1
.\tests\live-evidence\Assert-LiveEvidence.Tests.ps1
.\tests\live-evidence-review\Review-LiveEvidence.Tests.ps1
.\tests\evidence-history\Assert-EvidenceHistory.Tests.ps1
.\tests\release-attestation\Assert-ReleaseAttestation.Tests.ps1
.\tests\repository-governance\Assert-RepositoryGovernance.Tests.ps1
.\tests\pull-request-contract\Assert-PullRequestContract.Tests.ps1
.\.github\scripts\Assert-ProductScope.ps1
.\.github\scripts\Assert-LiveEvidence.ps1 -EvidenceRoot .\docs\evidence
.\.github\scripts\Assert-EvidenceHistory.ps1 -RepositoryRoot . -BaseCommit HEAD -WorkingTree
dotnet restore .\sutty.slnx --locked-mode -p:Platform=x64
dotnet build .\sutty.slnx -c Debug --no-restore -p:Platform=x64
dotnet run --project .\tests\sutty.Core.Security.SelfTest\sutty.Core.Security.SelfTest.csproj -c Debug --no-build
dotnet run --project .\tests\sutty.Command.SelfTest\sutty.Command.SelfTest.csproj -c Debug --no-build
dotnet run --project .\tests\sutty.Terminal.SelfTest\sutty.Terminal.SelfTest.csproj -c Debug --no-build
dotnet run --project .\tests\sutty.Setting.SelfTest\sutty.Setting.SelfTest.csproj -c Debug --no-build
dotnet run --project .\tests\sutty.Sftp.SelfTest\sutty.Sftp.SelfTest.csproj -c Debug --no-build
```

The pull request body is a required quality record. Keep every bilingual template heading, replace comment-only or unexplained N/A placeholders with substantive text, name only IDs that exist in `docs/REQUIREMENTS.md` and include at least one, state a reason when live validation was not run, and check every applicable Definition of Done item. Editing the body reruns the governance gate.

PR 본문은 필수 품질 기록입니다. 이중 언어 Template 제목을 모두 유지하고 주석 또는 이유 없는 N/A Placeholder를 실제 내용으로 바꾸며, `docs/REQUIREMENTS.md`에 존재하는 ID만 하나 이상 적고, 실환경 검증을 하지 않았다면 이유를 명시하며, 적용되는 완료 항목을 체크하세요. 본문을 수정하면 Governance Gate가 다시 실행됩니다.

Never commit passwords, tokens, private keys, passphrases, production hostnames, terminal transcripts, or unredacted diagnostics. Tests use generated synthetic values only.

비밀번호, token, 개인키, passphrase, 운영 Host, 터미널 transcript, redaction하지 않은 진단 정보는 커밋하지 않습니다. 테스트에는 실행 중 생성한 합성 값만 사용합니다.

## Definition of Done / 완료 정의

A change is done only when its scope and exclusions are explicit, resource ownership is deterministic, cancellation and timeout behavior are bounded, secrets and existing data are protected, focused tests pass, user-visible text is Korean/English, and documentation reflects the implemented state. Live-dependent behavior is not marked complete without recorded live evidence.

범위와 제외 항목, 리소스 소유권, 제한된 취소·timeout, secret과 기존 데이터 보호, 집중 테스트, 한국어·영어 UI, 구현 상태 문서가 모두 확인돼야 완료입니다. 실제 환경 의존 기능은 실행 증거 없이 완료로 표시하지 않습니다.
