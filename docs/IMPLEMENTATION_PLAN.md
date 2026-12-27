# Orcus SolarSystem WallpaperMachine — Windows 11 실시간 인터랙티브 태양계 바탕화면
## 마스터 구현 계획서 (IMPLEMENTATION_PLAN)

| 항목 | 값 |
|---|---|
| 문서 버전 | 1.0.12 |
| 기준일 | 2026-12-26 (KST) |
| 상태 | 구현 착수 승인본 — Phase 0부터 순서대로 실행 |
| 코드네임 / 제품명 | ORCUS / **Orcus SolarSystem WallpaperMachine** |
| 저장소 루트 | 폴더 이름은 정해 두지 않는다. 빌드와 스크립트가 이름에 기대지 않는다(문서 작성 시점 기준 빈 디렉터리, 신규 프로젝트) |
| 루트 네임스페이스 | `OrcusSolarSystemWallpaperMachine.*` |
| 1차 개발·검증 머신 | Windows 11 Home 10.0.26200 (25H2), i5-7500 / 16GB / GTX 1050 / 1920×1080 60Hz |

### 문서 규약

- **`[V-nn]`** : 문서 작성 시점에 실측하지 못한 OS/외부 API 동작. 모두 §10.1(Phase 0)의 검증 표에 **절차 · 판정 기준 · 실패 시 확정 대안**이 연결되어 있다. `[V-nn]`이 붙은 문장은 "설계 가정"이며, Phase 0 결과가 가정과 다르면 표에 적힌 대안으로 자동 전환한다(추가 의사결정 불필요).
- 수치 표기: **목표(Target)** = 반드시 맞춰야 하는 예산, **추정(Est.)** = 근거 있는 추정(실측으로 대체 예정), **공표(Published)** = 외부 출처 값(골든 테스트로 대조).
- 요구 수준: MUST(필수) / SHOULD(권장) / MAY(선택).
- **명령과 파일 이름**: §9.1의 배치와 §10.1~§10.6의 "생성·수정 파일", "검증 명령"은 착수 전의 설계다. 구현하면서 합치거나 이름을 바꾼 것이 많아 그대로 실행되지 않는 명령이 있다(예: `LayerProbe`, `npm`, `tools/e2e`). 지금 쓰는 명령은 [DEVELOPMENT.md](DEVELOPMENT.md)와 [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md)에 있다.
- ID 체계: `FR-nn` 기능 요구, `NFR-nn` 비기능 요구, `ADR-nnn` 의사결정, `M-xxx` 모듈, `T-xxx-nnn` 테스트, `INV-n` 설계 불변식, `R-nn` 리스크.

---

# 1. 문서 개요 및 요구사항 추적성 (RTM)

## 1.1 목적과 범위

실제 현재 시각의 태양계 천체 배치를 Windows 11 바탕화면(아이콘 뒤 레이어)에 실시간으로 렌더링하고, 바탕화면 위에서 직접 Hover/Click으로 천체 정보를 탐색하는 데스크톱 애플리케이션 v1.0의 **단일 기준 설계**를 정의한다. 이 문서 하나로 Phase 0(PoC)부터 Phase 6(패키징·QA)까지 구현에 착수할 수 있어야 한다.

## 1.2 설계 불변식 (Design Invariants)

모든 모듈·모든 Phase에서 깨지면 안 되는 규칙이다. 코드 리뷰와 테스트의 최상위 기준.

| ID | 불변식 | 근거 |
|---|---|---|
| **INV-1** | **입력은 관찰만 한다(Observe-only).** 마우스/키보드 이벤트를 차단·수정·합성·주입하지 않는다. | 바탕화면 고유 기능이 "구조적으로" 깨질 수 없게 한다(FR-08). 오탐이 발생해도 결과는 "패널이 하나 더 열림" 수준에 그친다. |
| **INV-2** | **Explorer 프로세스에 코드·메모리를 주입하지 않는다**(기본 구성). DLL 인젝션, 서브클래싱, `WriteProcessMemory` 금지. | 셸 안정성, AV/안티치트 오탐 최소화. |
| **INV-3** | **UI(WebView)는 상태 비저장(stateless).** 모든 상태의 원본은 Host이며 WebView는 언제든 파괴·재생성 가능하다. | Explorer 재시작, 렌더러 크래시, 딥슬립 복귀를 같은 경로로 처리. |
| **INV-4** | **첫 프레임은 네트워크 없이 그린다.** 렌더 경로는 로컬 데이터(캐시 → 시드 → 케플러)만 읽고, 네트워크는 백그라운드 갱신 전용. | 오프라인 복원력(FR-13), 콜드 스타트. |
| **INV-5** | **Layer 스레드는 절대 블로킹하지 않는다.** Explorer 창 트리에 자식으로 붙는 창의 소유 스레드에서는 I/O·DB·HTTP·동기 COM 호출 금지. | 교차 프로세스 부모-자식 창은 입력 큐가 결합되므로, 우리 스레드 정지가 바탕화면 정지로 전파될 수 있다. |
| **INV-6** | **비관리자 권한, 시스템 전역 설정 불변.** HKLM·서비스·드라이버·전역 훅 DLL 없음. 사용자 배경화면 설정은 건드리지 않는다(옵트인 기능 제외) 그리고 종료 시 원복한다. | 최소 권한, 깨끗한 제거. |
| **INV-7** | **한 알고리즘은 한 곳에만 구현한다.** 불가피한 중복(C#·TS 양쪽 Hermite 보간)은 공유 골든 픽스처로 동치성을 강제한다. | 천문 계산 불일치 방지. |

## 1.3 기능 요구사항 (FR)

| ID | 요구사항 | 수준 |
|---|---|---|
| FR-01 | 태양 + 8행성(수성~해왕성)의 현재 시각 기준 실제 위치 렌더링 | MUST |
| FR-02 | 주요 위성(달, 갈릴레이 4대 위성, 타이탄, 카론 등) — 확대/선택 시 표시 옵션 | MUST |
| FR-03 | IAU 공식 왜소행성 5종: (1) Ceres, (134340) Pluto, (136108) Haumea, (136472) Makemake, (136199) Eris | MUST |
| FR-04 | 왜소행성 후보 기본 확장 세트: (90482) Orcus(+Vanth), (50000) Quaoar, (225088) Gonggong, (90377) Sedna | MUST |
| FR-05 | JSON/SQLite 설정만으로 소천체·탐사선을 추가하는 플러그인형 카탈로그 | MUST |
| FR-06 | Hover 툴팁: 국문/영문 이름, 분류, 현재 태양 거리(AU), 요약 배지 | MUST |
| FR-07 | Click 상세 패널: 실시간 텔레메트리·물리 제원·위성·탐사 이력 + 해당 궤도 강조 | MUST |
| FR-08 | 바탕화면 고유 기능 보존: 아이콘 클릭/더블클릭/드래그 앤 드롭/러버밴드/우클릭 메뉴 | MUST |
| FR-09 | 시각 표시: 시스템 UTC 기준, 표시 시간대 자동 감지(실패 시 KST), KST/UTC 전환 | MUST |
| FR-10 | 타임 머신: 과거/미래 탐색(±연·일), 재생 속도, 현재 복귀 | MUST |
| FR-11 | 스케일 프리셋 4종(내태양계/8행성 표준/Kuiper+/심우주) + 뷰 모드(탑다운/틸트) | MUST |
| FR-12 | 작업 표시줄·아이콘 영역을 피하는 Safe Zone 레이아웃 | MUST |
| FR-13 | 오프라인 복원력: 네트워크·JPL 장애 시 즉시 로컬 캐시/케플러 전파로 전환 | MUST |
| FR-14 | 전체화면 앱/게임, RDP, 배터리 절전, 모니터 절전 시 FPS 스로틀/정지 | MUST |
| FR-15 | 다중 모니터, 혼합 DPI(100/125/150/200%), 해상도 변경·핫플러그 대응 | MUST |
| FR-16 | `explorer.exe` 재시작 자동 재바인딩, 종료/크래시 시 원래 바탕화면 복원 | MUST |
| FR-17 | 시스템 트레이 메뉴 + 설정 창 | MUST |
| FR-18 | 한국어/영어 i18n | MUST |
| FR-19 | 자동 시작 등록, 설치/제거, 포터블 배포 | MUST |
| FR-20 | 천체 겹침 시 클러스터 선택 메뉴(Disambiguation) | SHOULD |

## 1.4 비기능 요구사항 (NFR)

| ID | 요구사항 | 목표(기준 하드웨어, §8.1 상세) |
|---|---|---|
| NFR-01 | CPU/GPU 사용률 | 유휴 CPU ≤ 0.3%, 호버 ≤ 4%, 타임 스크럽 ≤ 10%; 유휴 GPU ≤ 1% |
| NFR-02 | 메모리/VRAM | 전체 프로세스 합 Private WS ≤ 320MB(유휴), VRAM 유휴 ≤ 320MB · 활성 ≤ 384MB @1080p(WebView2 기본 비용 포함, §8.1) |
| NFR-03 | 입력 경로 안전성 | 입력 콜백 p99 ≤ 50µs, 시스템 입력 지연 유발 0건 |
| NFR-04 | 천문 정확도 | Horizons 소스 ≤ 5×10⁻⁶ AU, 폴백 화면 오차 ≤ 2px(§11.1) |
| NFR-05 | OS 호환성 | Windows 11 23H2(레거시 계층) + 24H2/25H2 이후(신규 계층) |
| NFR-06 | 보안 | CSP, 네비게이션 차단, IPC 스키마 검증, 비관리자 실행 |
| NFR-07 | 개인정보 | 원격 측정 없음, 로그에 PII 없음 |
| NFR-08 | 접근성 | 대비 ≥ 4.5:1, 색맹 팔레트, 텍스트 스케일, 축소 모션 |
| NFR-09 | 복구성 | Explorer 재시작 후 ≤ 5s 자동 복구, 크래시 후 바탕화면 원복 |
| NFR-10 | 유지보수성 | 단위 테스트 커버리지(천체력·FSM·스케일) ≥ 85%, IPC 스키마 우선 |
| NFR-11 | 네트워크 예의 | 동시 요청 1, 최소 간격 1.5s, 일일 상한 200건, 백오프·서킷 브레이커 |
| NFR-12 | 시작 시간 | 콜드 스타트 첫 프레임 ≤ 2.5s, 웜 ≤ 1.2s |

## 1.5 제외 범위 (Non-Goals, v1.0)

| 제외 항목 | 사유 / 처리 |
|---|---|
| 실제 크기 비율 렌더링(천체 반지름:거리 실척) | 화면상 불가시. 비선형 스케일로 대체(§6) |
| 자유 3D 카메라(궤도 회전) | 프리셋·틸트 전환으로 한정. 평면에서의 확대와 이동은 1.0.6부터 바탕화면에서도 된다(§4.7.5). 바탕화면의 입력은 여전히 가로채지 않는다(INV-1) |
| 별자리·실제 밤하늘 오버레이, 일식/정렬 알림, 혜성·실시간 소행성 | v1.1/v2.0(§12) |
| 터치/펜 제스처 | 마우스 전용. 터치는 바탕화면 기본 동작만 유지 |
| 자동 업데이트, 원격 측정, 클라우드 동기화 | v1.1 검토. v1.0은 수동 업데이트 |
| Windows 10, ARM64, x86 | x64 Windows 11 전용. ARM64는 v1.1 |
| 사용자 배경화면 위에 반투명 합성 | 레이어는 불투명. 원 배경화면은 종료 시 복원 |
| 1900년 이전/2100년 이후 타임 머신 | 시드 천체력 범위 밖. v1.1에서 저정밀 확장 |
| 안티치트 호환 "보증" | 보증 불가. 전체화면 감지 시 입력 감지 해제로 위험 최소화(§4.10) |

## 1.6 성공 지표 (KPI)

| ID | 지표 | 합격 기준 | 측정 |
|---|---|---|---|
| K1 | 바탕화면 기능 회귀 | 0건 | T-INP-005, T-OS-10~17 전부 통과 |
| K2 | 유휴 자원 | CPU ≤ 0.3%(10분 평균), GPU ≤ 1% | T-PERF-001 |
| K3 | 호버 응답 | 하이라이트 p95 ≤ 50ms, 툴팁 가시 p95 ≤ 250ms | T-UI-001 |
| K4 | 패널 응답 | 클릭→첫 페인트 p95 ≤ 150ms(웜) / ≤ 600ms(콜드) | T-UI-002 |
| K5 | 위치 정확도 | §11.1 허용 오차표 전 항목 통과 | T-EPH-003/004/006 |
| K6 | Explorer 재시작 복구 | ≤ 5s, 20회 중 20회 성공 | T-LAY-003 |
| K7 | 오프라인 기동 | 첫 프레임 ≤ 2.5s, 빈 화면 0회 | T-EPH-007, T-OS-37 |
| K8 | 게임 친화성 | 전체화면 진입 후 렌더 정지 ≤ 1s, 입력 감지 해제 ≤ 250ms | T-POL-001, T-INP-008 |
| K9 | 장시간 안정성 | 24h 소크 메모리 증가 ≤ 5%, 핸들 누수 0 | T-PERF-005 |
| K10 | 크래시 프리 | 2주 도그푸딩 크래시 프리 세션 ≥ 99.5% | Phase 6 |

## 1.7 모듈 목록

| 모듈 ID | 이름 | 프로젝트 | 책임 |
|---|---|---|---|
| M-HOST | Host / App Core | `OrcusSolarSystemWallpaperMachine.Host` | 컴포지션 루트, 스레드·수명주기, CLI, 단일 인스턴스 |
| M-LAYER | Desktop Layer Manager | `OrcusSolarSystemWallpaperMachine.Desktop` | 토폴로지 탐지·바인딩·재바인딩, 모니터/DPI, Safe Zone, 복원 |
| M-INPUT | Input Router | `OrcusSolarSystemWallpaperMachine.Input` | Raw Input/LL 훅, 링 버퍼, 게이팅, 히트테스트, 포인터 FSM |
| M-ICON | Icon Guard | `OrcusSolarSystemWallpaperMachine.Input` | 아이콘 점유 맵(IFolderView), 무효화, 폴백 전략 |
| M-EPH | Ephemeris Engine | `OrcusSolarSystemWallpaperMachine.Ephemeris` | 시간계, Horizons 클라이언트, 케플러 전파, 샘플 스토어, 스케줄러 |
| M-DATA | Local Cache / DB | `OrcusSolarSystemWallpaperMachine.Data` | SQLite(app/cache/seed), 마이그레이션, 카탈로그 임포트 |
| M-IPC | IPC Bridge | `OrcusSolarSystemWallpaperMachine.Ipc` | 메시지 봉투, 스키마 검증, 라우팅, WebView별 구독 |
| M-RENDER | WebView2 Renderer | `src/ui` (layer) | WebGL2 씬, 스케일/투영, 라벨, HUD, 히트 영역 발행 |
| M-UI | Tooltip / Panel / Settings | `src/ui` (panel, settings) | 툴팁, 상세 패널, 설정, 타임 머신, i18n |
| M-POLICY | Power / Policy Monitor | `OrcusSolarSystemWallpaperMachine.Policy` | 전체화면·가림·전원·세션 감지, FPS 정책 FSM |
| M-TRAY | Tray / Companion | `OrcusSolarSystemWallpaperMachine.Host` | 트레이 아이콘·메뉴, 패널/설정 창 호스팅 |
| M-GUARD | Guardian | `OrcusSolarSystemWallpaperMachine.Guardian` | 프로세스 감시, 비정상 종료 시 바탕화면 복원·재기동 |
| M-PKG | Packaging | `installer/`, `build/` | 설치본, 포터블, 제거, 복구 스크립트 |

## 1.8 요구사항 추적 매트릭스 (RTM)

테스트 ID는 §11에 정의. `T-OS-nn`은 §11.2 OS 통합 체크리스트 항목.

| 요구사항 | 아키텍처 모듈 | 구현 Phase | 검증 테스트 |
|---|---|---|---|
| FR-01 | M-EPH, M-DATA, M-RENDER | P1, P3 | T-EPH-003, T-EPH-006, T-REN-003 |
| FR-02 | M-EPH, M-RENDER, M-UI | P1, P3, P4 | T-EPH-010, T-REN-003 |
| FR-03 | M-EPH, M-DATA, M-RENDER | P1, P3 | T-EPH-004, T-REN-003 |
| FR-04 | M-EPH, M-DATA, M-RENDER | P1, P3 | T-EPH-004, T-DATA-002 |
| FR-05 | M-DATA, M-EPH | P1 | T-DATA-002, T-SEC-005 |
| FR-06 | M-INPUT, M-RENDER, M-UI | P4 | T-INP-004, T-UI-001 |
| FR-07 | M-INPUT, M-UI, M-TRAY, M-EPH | P4 | T-UI-002, T-EPH-008 |
| FR-08 | M-INPUT, M-ICON, M-LAYER | P0, P2, P4 | T-INP-005, T-OS-10~17 |
| FR-09 | M-EPH(시간계), M-UI | P1, P5 | T-EPH-001, T-EPH-009, T-UI-004 |
| FR-10 | M-EPH, M-UI | P5 | T-UI-005 |
| FR-11 | M-RENDER | P3 | T-REN-001, T-REN-002 |
| FR-12 | M-LAYER, M-RENDER | P2, P3 | T-LAY-006, T-OS-18~20 |
| FR-13 | M-EPH, M-DATA | P1 | T-EPH-007, T-OS-37~40 |
| FR-14 | M-POLICY, M-INPUT | P5 | T-POL-001, T-POL-002, T-INP-008, T-OS-21~25, 31~36 |
| FR-15 | M-LAYER, M-RENDER | P2 | T-LAY-004, T-OS-26~30 |
| FR-16 | M-LAYER, M-GUARD | P2, P6 | T-LAY-003, T-LAY-005, T-OS-05, 06, 42 |
| FR-17 | M-TRAY, M-UI | P5 | T-UI-004, T-UI-007 |
| FR-18 | M-UI | P5 | T-UI-003 |
| FR-19 | M-PKG | P5, P6 | T-PKG-001~004, T-OS-41, 43 |
| FR-20 | M-INPUT, M-UI | P4 | T-INP-007 |
| NFR-01 | M-RENDER, M-POLICY | P3, P5, P6 | T-PERF-001, T-PERF-002 |
| NFR-02 | M-RENDER, M-HOST | P3, P6 | T-PERF-003 |
| NFR-03 | M-INPUT | P0, P4 | T-INP-001, T-INP-006 |
| NFR-04 | M-EPH | P1 | T-EPH-002~008, 010 |
| NFR-05 | M-LAYER | P0, P2 | T-LAY-001, T-LAY-002, T-OS-01~09 |
| NFR-06 | M-IPC, M-HOST | P1~P6 | T-SEC-001~005 |
| NFR-07 | M-HOST | P6 | T-SEC-004 |
| NFR-08 | M-UI, M-RENDER | P5 | T-UI-006 |
| NFR-09 | M-LAYER, M-GUARD | P2, P6 | T-LAY-003, T-LAY-005, T-DATA-004 |
| NFR-10 | 전체 | P1~P6 | 커버리지 리포트, T-IPC-001 |
| NFR-11 | M-EPH | P1 | T-EPH-007 |
| NFR-12 | M-HOST, M-RENDER | P6 | T-PERF-004 |

---

# 2. 기술 스택 선정 및 ADR

## 2.1 후보 호스트 아키텍처 비교

### 2.1.1 정량 비교 (추정치 — Phase 0·6 실측으로 대체)

| 지표 | (A) .NET 10 LTS + Win32 Host + WebView2 | (B) Rust(Tauri) + WebView2 | (C) C++/Win32 + Direct2D/D3D11 | (D) Python + Qt/WebView2 |
|---|---|---|---|---|
| Host 프로세스 Private WS | 40~60MB | 8~15MB | 5~10MB | 80~120MB |
| 전체 메모리(렌더러 포함) | 290~330MB | 260~300MB | 50~80MB(D2D) / ~260MB(WebView2 사용 시) | 350~500MB |
| 콜드 스타트(첫 프레임) | 1.2~2.5s | 1.0~2.0s | 0.2~0.5s(D2D) | 2.5~5s |
| 배포 크기 | 75~110MB(self-contained) | 10~15MB | 5~10MB | 150~250MB |
| v1.0 예상 공수(시니어 1인) | 14~16주 | 18~22주 | 26~34주 | 14~18주(리스크 높음) |
| 런타임 지원 기한 | .NET 10 LTS: 2028-11까지 | 컴파일 산출물(런타임 무관), Tauri 릴리스 주기 추종 | 컴파일 산출물 | CPython·Qt 버전 추종 |

> .NET 8/9는 2026-11 지원 종료. .NET 스택 평가는 **.NET 10 LTS** 단독 기준.

### 2.1.2 가중 정성 평가 (1~5점, 가중치 합 100)

| 평가 기준 | 가중치 | A | B | C | D | 비고 |
|---|---:|---:|---:|---:|---:|---|
| Win32/Shell COM 상호운용 생산성 | 15 | 4 | 4 | 5 | 2 | A: CsWin32 소스 생성기, B: `windows-rs` |
| 입력 경로 안전성(GC·지연) | 10 | 4 | 5 | 5 | 1 | A는 Raw Input 채택으로 GC 영향 제거(ADR-003). D는 GIL로 훅 타임아웃 고위험 |
| 메모리 풋프린트 | 10 | 3 | 4 | 5 | 2 | WebView2를 쓰는 한 A/B 차이는 Host분(30~45MB)뿐 |
| 콜드 스타트 | 5 | 3 | 4 | 5 | 2 | |
| UI/i18n 생산성(패널·설정·한글) | 15 | 5 | 5 | 2 | 3 | C는 텍스트 레이아웃·스크롤·IME 전부 직접 구현 |
| 렌더링 품질/3D | 10 | 4 | 4 | 4 | 3 | A/B는 WebGL2, C는 완전 제어 가능하나 공수 큼 |
| 데이터 파이프라인(HTTP/SQLite/테스트) | 10 | 5 | 3 | 2 | 4 | |
| 패키징/배포 | 5 | 4 | 4 | 3 | 2 | |
| 장기 지원/생태계 | 10 | 5 | 3 | 4 | 3 | |
| 디버깅/진단 도구 | 5 | 5 | 3 | 3 | 3 | `dotnet-trace/counters`, VS 디버거 |
| 구현 리스크(낮을수록 고득점) | 5 | 4 | 3 | 2 | 2 | B: Tauri 창 모델 우회 필요 |
| **가중 합계 (500점 만점)** | 100 | **425** | **395** | **370** | **250** | |
| **환산(100점)** | | **85.0** | **79.0** | **74.0** | **50.0** | |

### 2.1.3 기각 사유 요약

| 후보 | 기각 사유 |
|---|---|
| (B) Rust/Tauri | Tauri의 가치(창 관리·번들러·플러그인)는 "자기 소유 top-level 창"을 전제한다. 본 프로젝트는 WebView를 **타 프로세스(Explorer) 창의 자식**으로 넣어야 해서 `tao/wry` 창 계층을 우회해 `windows-rs` + `webview2-com`을 직접 다뤄야 하고, 그 순간 Tauri 이점 대부분이 사라진다. 메모리 이득은 Host분 30~45MB에 그친다(전체의 ~12%). Raw Input 채택으로 GC 지연 우려가 해소되어 Rust의 최대 장점이 결정 요인이 되지 못한다. → **차선책으로 보존**(§12.3 탈출구). |
| (C) C++/Direct2D | 자원 효율 최상이나 상세 패널·설정·i18n·스크롤·접근성·한글 타이포그래피를 전부 직접 구현해야 한다. 공수 2배, UI 품질 리스크. WebView2를 섞으면 메모리 이점도 소멸. |
| (D) Python/Qt | 저수준 입력 콜백이 GIL에 묶여 지연 리스크 최대. 배포 크기·기동 시간·메모리 모두 열세. Qt WebEngine은 WebView2보다 무겁고 Explorer 자식 창 임베딩 사례가 빈약. |

## 2.2 렌더링 엔진 비교

기준: GTX 1050(2GB VRAM) / 1920×1080, 그리고 4K·혼합 DPI 확장.

| 평가 항목 | (R1) Canvas 2D + SVG 하이브리드 | (R2) WebGL2(Three.js) + DOM 오버레이 | (R3) Direct2D(+D3D11) 네이티브 |
|---|---|---|---|
| 유휴 비용(이벤트 구동) | 0에 수렴 | 0에 수렴(온디맨드 렌더) | 0에 수렴 |
| 상호작용 60FPS GPU 부하 @1080p (Est.) | 6~12% (전면 재그리기 시 래스터 비용↑) | 5~12% | 3~8% |
| 4K 확장성 | 낮음(픽셀 4배 → 전면 재그리기 비용 급증) | 높음(필레이트 여유, 렌더 스케일 조절 가능) | 높음 |
| VRAM @1080p (Est.) | 60~100MB(컴포지터 타일 중심) | 110~160MB(백버퍼·RT·텍스처)로 추정했으나 실측은 225~313MB. 브라우저 GPU 프로세스의 기본 비용이 대부분 `[V-16]` | 40~80MB |
| 전력 효율 | 좋음 | 좋음(온디맨드 전제) | 최상 |
| 한글 폰트 가독성 | 캔버스 텍스트는 서브픽셀/힌팅 열세, SVG/DOM 병용 시 양호 | **DOM 오버레이로 DirectWrite 품질 그대로** | DirectWrite 최상(직접 레이아웃) |
| 3D 궤도 경사각 | 투영을 직접 계산하면 가능하나 깊이·차폐는 수작업 | 정사영 카메라 + 깊이 정렬/버퍼 | 수작업(또는 D3D11 전환) |
| 셰이더(구체 음영·대기 림·고리 차폐) | 불가(프리렌더 스프라이트로 근사) | **가능(임포스터 구체 프래그먼트 셰이더)** | D2D 효과 한계, D3D11 필요 |
| 텍스처 품질(행성 맵·회전) | 낮음 | 높음 | 높음(D3D11 시) |
| 궤도선 품질(굵기·AA·위상 그라데이션) | 좋음 | 좋음(스크린 스페이스 쿼드 라인) | 좋음 |
| 히트테스트 좌표 정합 | 쉬움 | 쉬움(동일 투영 함수 재사용) | 쉬움 |
| 패널/설정 UI와 코드 공유 | 높음 | 높음 | 없음(UI 스택 이원화) |
| 개발 생산성 | 높음 | 높음 | 낮음 |

**결론: (R2) WebGL2(Three.js) 씬 + DOM/CSS 오버레이(라벨·툴팁·HUD) + SVG(패널 미니 다이어그램).**

## 2.3 ADR (Architecture Decision Records)

### ADR-001 — Host 런타임: .NET 10 LTS, C#, 순수 Win32 Host (WPF/WinForms 미사용)

- **상태**: 확정
- **맥락**: Host의 일은 Win32 창·셸 COM·Raw Input·전원 이벤트·HTTP·SQLite. 화면에 보이는 UI는 전부 WebView2 안에 있다.
- **결정**: `net10.0-windows` TFM, `UseWPF=false`, `UseWindowsForms=false`. Win32/COM은 `Microsoft.Windows.CsWin32` 소스 생성기로 P/Invoke. 창은 `RegisterClassEx`/`CreateWindowEx` 직접 생성, 메시지 루프 직접 구동. WebView2는 `CoreWebView2Environment.CreateCoreWebView2ControllerAsync(hwnd)` 코어 API만 사용.
- **근거**: XAML UI가 필요 없으므로 WPF는 순수 비용(Est. +30~50MB, 기동 +150ms, HwndHost 에어스페이스/DPI 이중 처리). 순수 Win32 Host는 창 스타일·Z-order·메시지를 완전 제어할 수 있어 Explorer 자식 창 임베딩에 유리.
- **배포 형태**: self-contained, x64, ReadyToRun, 단일 폴더. `PublishTrimmed=false`(WebView2 .NET SDK가 내장 COM interop에 의존 → 트리밍/Native AOT 비호환 리스크 회피). Workstation GC + Concurrent, TieredPGO on.
- **기각**: WPF Host(불필요한 프레임워크), Native AOT Host(WebView2 SDK COM interop 제약).
- **결과**: Guardian만 Native AOT(ADR-011). Host는 관리 코드이므로 입력 경로에서 GC 영향을 받지 않도록 ADR-003을 함께 채택.

### ADR-002 — 렌더러: WebView2(Evergreen) + WebGL2(Three.js) + DOM 오버레이

- **상태**: 확정
- **결정**: 씬은 단일 WebGL2 컨텍스트(Three.js `WebGLRenderer`, WebGPU 렌더러 미사용). 라벨·툴팁·HUD는 캔버스 위 DOM. 패널/설정은 Preact. 빌드는 Vite + TypeScript strict. 버전은 Phase 1 착수 시점의 최신 안정판을 lockfile(`package-lock.json`, `packages.lock.json`)로 고정하고 이후 의도적 업그레이드만 허용.
- **근거**: §2.2. 셰이더 기반 구체 음영·고리 차폐·경사 궤도는 R2만 저비용으로 충족. 한글 텍스트는 DOM이 최상. 패널/설정과 한 코드베이스.
- **WebView2 런타임**: Evergreen(Windows 11 기본 탑재). Fixed Version은 +250MB 이상과 자체 보안 패치 부담으로 기각. 최소 버전은 Phase 0에서 확정한 SDK 요구 버전으로 검사하고, 미달/부재 시 안내 후 정적 폴백 화면.
- **온디맨드 렌더**: 연속 루프 금지(ADR-014).
- **기각**: R1(셰이더·4K), R3(UI 이원화·공수).

### ADR-003 — 입력 감지: Observe-only, Raw Input 1순위 / `WH_MOUSE_LL` 2순위

- **상태**: 확정 (세부 §4.3)
- **결정**: 마우스 감지는 `RegisterRawInputDevices(RIDEV_INPUTSINK)` + `GetCursorPos`를 기본 백엔드로 한다. `WH_MOUSE_LL`은 Raw Input 등록 실패 또는 자가 진단 실패 시에만 쓰는 폴백. 어느 백엔드든 이벤트를 **삼키지 않는다**(INV-1).
- **근거**: Raw Input은 입력 체인에 끼지 않으므로 `LowLevelHooksTimeout`·시스템 전역 입력 지연·훅 묵시 해제 문제가 원천적으로 없다. 모든 게임이 쓰는 API라 안티치트 관점에서도 가장 평범하다. 클릭을 삼킬 필요가 없다는 점(빈 바탕화면 좌클릭은 부작용이 "아이콘 선택 해제"뿐)이 이 결정을 가능하게 한다.
- **기각**: 폴링 전용(짧은 클릭 유실), Explorer 서브클래싱/인젝션(INV-2 위반), 레이어 창을 아이콘 위로 올리는 방식(FR-08 위반).

### ADR-004 — 아이콘 공존: `IFolderView` 점유 맵 1순위

- **상태**: 확정 (세부 §4.6)
- **결정**: 바탕화면 아이콘 위치를 셸 자동화 COM(`IShellWindows → IShellBrowser → IFolderView2`)으로 읽어 **점유 사각형 맵**을 만들고 캐시한다. 포인터가 점유 사각형 위에 있으면 호버/클릭을 무시한다. `LVM_HITTEST` 교차 프로세스 메모리 방식은 구현하되 기본 비활성(옵트인).
- **근거**: 문서화된 COM 경로, 타 프로세스 메모리 쓰기 없음, 입력 경로에서 O(1) 조회. INV-1 덕분에 캐시가 잠깐 낡아도 무해.

### ADR-005 — 상세 패널은 독립 top-level 팝업 창, 툴팁은 레이어 내부 DOM

- **상태**: 확정 (세부 §4.9)
- **결정**: 패널/설정/클러스터 선택은 Host 소유의 독립 팝업 창(별도 WebView2). 툴팁·하이라이트 링은 레이어 WebView 내부 DOM(비대화형).
- **근거**: 레이어는 아이콘 뒤에 있어 실제 포커스·키보드·스크롤·링크 클릭을 받을 수 없다. 패널은 이 전부가 필요하다. 툴팁은 상호작용이 없고 하이라이트와 같은 프레임에 합성되어야 하므로 레이어 내부가 최적.

### ADR-006 — 데스크톱 레이어링: 기능 탐지 기반 듀얼 토폴로지, 모니터별 자식 창

- **상태**: 확정 (세부 §3)
- **결정**: OS 빌드 번호가 아니라 **실제 창 계층을 탐지**해 `Raised`(24H2+: Progman 자식) / `Legacy`(top-level WorkerW 자식) 중 하나로 바인딩한다. 레이어 창은 `WS_CHILD | WS_DISABLED`로 만들어 히트테스트에서 완전히 투명하게 한다.
- **근거**: 24H2 계층 변경은 빌드·누적 업데이트·기능 플래그에 따라 점진 배포되어 버전 스니핑이 불안정하다.

### ADR-007 — 천체력: Horizons 벡터 → 샘플 그리드 → Hermite 보간, 시드 DB 내장, 세그먼트 푸시

- **상태**: 확정 (세부 §5)
- **결정**:
  1. 위치 데이터의 단일 표현은 **균일 시간 격자의 상태 벡터 샘플**(ECLIPJ2000, AU, AU/day, TDB).
  2. 소스 우선순위: `cache.db`(Horizons 실시간 수신) → `seed.db`(빌드 시 Horizons에서 생성해 동봉, 1900~2100) → 케플러 전파로 **같은 격자의 샘플을 생성**. **v0.1.0에는 `seed.db`를 넣지 않는다**(1.0.8). 이 문서에서 "시드가 받친다"고 한 자리는 v0.1.0에서 케플러 근사가 맡는다.
  3. Host는 샘플 세그먼트를 UI로 푸시하고, UI는 3차 Hermite 보간만 수행한다. 케플러 솔버는 C#에만 존재(INV-7).
- **근거**: 시드 DB로 첫 실행·영구 오프라인에서도 정밀 등급을 보장(INV-4). 소스가 무엇이든 UI 알고리즘이 하나. 60FPS 타임 스크럽에 IPC 왕복이 없다.
- **기각**: 프레임마다 Host가 위치 계산 후 푸시(IPC 과다), UI에서 직접 Horizons 호출(CSP·보안·레이트 제어 불가).

### ADR-008 — 스케일: 구간별 로그(Piecewise-log, PCHIP) 프리셋 + 방향 보존 방사 리매핑

- **상태**: 확정 (세부 §6.1). **1.0.3에서 기본값을 실제 선형으로 바꿨다**: 아래 압축 법칙은 "가독성 압축" 모드로 남는다.
- **결정**: 태양 거리 `r`을 화면 반경 `ρ(r)`로 보내는 단조 함수를 프리셋별 매듭표(knot)로 정의하고 로그 영역에서 단조 3차(PCHIP) 보간한다. 3D 방향 벡터는 보존(`p' = ρ(|r|)·r̂`). 순수 로그·거듭제곱은 고급 옵션으로 제공.
- **근거**: 순수 로그/거듭제곱은 금성–지구 간격(1080p에서 13~20px)이 최소 히트 간격을 만족하지 못하는 프리셋이 생긴다(§6.1 수치). 매듭표는 "인접 궤도 최소 간격"을 설계 제약으로 직접 보장.

### ADR-009 — 저장소: SQLite 3파일 분리 + JSON 카탈로그가 정적 메타데이터의 원본

- **상태**: 확정 (세부 §9.2)
- **결정**: `app.db`(카탈로그 임포트 결과·설정, 소중함), `cache.db`(동적 천체력·감사 로그, 폐기 가능), `seed.db`(동봉, 읽기 전용). 라이브러리는 `Microsoft.Data.Sqlite`(ORM 없음). 정적 메타데이터의 원본은 JSON 카탈로그이며 DB는 임포트된 조회용 사본.
- **근거**: 캐시 손상 시 설정을 잃지 않고 `cache.db`만 재생성. 시드는 앱 업데이트로 파일 교체. JSON은 사람이 편집·diff·검증하기 쉽다(FR-05).

### ADR-010 — IPC: WebMessage 위 버전드 JSON 봉투, 스키마 우선, Host Object 금지

- **상태**: 확정 (세부 §9.4)
- **결정**: `chrome.webview.postMessage` / `PostWebMessageAsJson`만 사용. `AddHostObjectToScript` 금지. 메시지 스키마(JSON Schema)가 원본이고 C# DTO·TS 타입은 여기서 검증/생성. 대용량 수치는 Float64 LE를 base64로 실어 보낸다.
- **근거**: 공격 표면 최소화, 양방향 타입 안전, 버전 협상 가능.

### ADR-011 — 프로세스 모델과 크래시 안전: Guardian(Native AOT) + 잠금 파일 + 복원 CLI

- **상태**: 확정 (세부 §3.7)
- **결정**: 초소형 감시 프로세스 `OrcusSolarSystemWallpaperMachine.Guardian.exe`가 Host를 기동·감시한다. Host 비정상 종료 시 바탕화면을 복원하고 크래시 루프 한도 내에서 재기동한다. 추가로 `layer.lock` 잠금 파일(다음 기동 시 잔재 정리), `OrcusSolarSystemWallpaperMachine.App.exe --restore`, `scripts/portable/Restore-Desktop.ps1`을 제공한다.
- **근거**: 작업 관리자 강제 종료처럼 프로세스 내부 핸들러가 돌 수 없는 경우까지 "깨끗한 복원"을 보장하려면 외부 프로세스가 필요.
- **대안**: Native AOT 링크 도구(MSVC)가 없는 빌드 환경에서는 Guardian을 일반 R2R 실행 파일로 빌드(메모리 Est. 15~20MB).
- **구현(1.0.5)**: 상주 앱이 먼저 뜨고 `OrcusSolarSystemWallpaperMachine.Guardian.exe --watch <프로세스 번호>`를 시작한다. 일반 .NET 실행 파일이며, 1.0.6의 배포본도 Native AOT가 아니라 상주 앱과 같은 자체 포함 런타임을 함께 쓴다. MSVC 링크 도구가 없는 환경에서도 만들 수 있게 하려는 것이다.

### ADR-012 — 다중 모니터: Per-Monitor 레이어 창, 기본값 "주 모니터만"

- **상태**: 확정 (세부 §3.5)
- **결정**: 모니터마다 독립 레이어 창 + 독립 WebView 컨트롤러. 기본은 주 모니터에만 표시하고 나머지 모니터는 원래 배경화면 그대로 둔다. 옵션: `all`(모니터별 동일 씬), `span`(모든 모니터 DPI가 같을 때만, 아니면 `all`로 자동 강등).
- **근거**: 하나의 WebView는 래스터 배율이 하나라 혼합 DPI Span이 흐려진다. 모니터당 렌더러 프로세스(Est. +60~80MB)가 들므로 기본값은 보수적으로.

### ADR-013 — 패키징: 사용자 단위 Inno Setup 설치본 + 포터블 ZIP

- **상태**: 확정 (세부 §10.7)
- **결정**: 관리자 권한 없는 per-user 설치(`%LOCALAPPDATA%\Programs\OrcusSolarSystemWallpaperMachine`), 데이터는 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`. 포터블은 실행 파일 옆 `portable.flag` 존재 시 `.\data`를 사용. 자동 시작은 `HKCU\...\Run`. 코드 서명은 공개 배포 시 필수(§12.2).
- **기각**: MSIX(서명 인증서 필수, 패키지 가상화가 셸 통합 진단을 복잡하게 함), MSI/WiX(per-user 시나리오에 과함).

### ADR-014 — 유휴 렌더링: 이벤트 구동(온디맨드), 연속 루프 금지

- **상태**: 확정 (세부 §8.2)
- **결정**: 실시간 모드에서 씬은 60초마다 1프레임, HUD 시계는 1초마다 확인하되 DOM 텍스트는 글자가 바뀔 때만 갱신(초 표시를 끄면 1분에 한 번). `requestAnimationFrame`은 전환 애니메이션·타임 스크럽 동안에만 요청한다.
- **근거**: 실시간 속도에서 가장 빠른 수성도 1080p 표준 프리셋에서 시간당 0.3px 미만 이동한다. 연속 렌더는 전력 낭비.

### ADR-015 — 시간계: UTC → TT → TDB, 표 기반 ΔAT

- **상태**: 확정 (세부 §5.4)
- **결정**: 내부 시간축은 `JD_TDB`. 윤초표는 카탈로그 데이터로 관리. 1972년 이전과 표 범위 이후는 ΔT 근사식/최종값 고정.

## 2.4 최종 스택 요약

| 계층 | 선택 |
|---|---|
| Host | C# / .NET 10 LTS, x64, self-contained + ReadyToRun, 순수 Win32(CsWin32) |
| Guardian | C# / .NET 10 Native AOT 콘솔 없는 Win32 실행 파일 |
| 렌더러 | WebView2 Evergreen, TypeScript, Three.js(WebGL2), Preact + Signals, Vite |
| 데이터 | SQLite(`Microsoft.Data.Sqlite`), JSON 카탈로그(JSON Schema 검증) |
| 네트워크 | `HttpClient`(HTTP/2, TLS 1.2+), `Polly.Core` 회복 탄력성 파이프라인 |
| 로깅 | Serilog + 롤링 파일(CLEF/JSON), 크기 상한 |
| 테스트 | xUnit v3, NSubstitute, Verify(스냅샷), JsonSchema.Net / Vitest, Playwright |
| 폰트 | Pretendard Variable(동봉, OFL) → Segoe UI Variable → Malgun Gothic |
| 패키징 | Inno Setup 7(per-user), 포터블 ZIP |
| 툴체인 | .NET SDK 10(`global.json` 고정), Node.js 24 LTS, MSVC 링커(Guardian AOT용) |

## 2.5 전체 컴포넌트 아키텍처

```
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ OrcusSolarSystemWallpaperMachine.Guardian.exe  (Native AOT, 목표 < 5MB)                   │
│  · Host 기동/프로세스 핸들 대기 → 비정상 종료 시 바탕화면 복원 + 재기동(크래시 루프 제한)   │
└───────────────▲──────────────────────────────────────────────────────────────────────────┘
                │ spawn / WaitForSingleObject / named pipe(제어)
┌───────────────┴──────────────────────────────────────────────────────────────────────────┐
│ OrcusSolarSystemWallpaperMachine.exe  (Host · .NET 10 · x64 · PerMonitorV2 · asInvoker)   │
│                                                                                          │
│  ┌──────────────┐  ┌─────────────────────┐  ┌────────────────────┐  ┌─────────────────┐  │
│  │ App Core     │  │ Desktop Layer Mgr   │  │ Input Router       │  │ Power/Policy    │  │
│  │ DI·설정·수명  │  │ probe/bind/rebind   │  │ RawInput | LL hook │  │ Monitor (FSM)   │  │
│  │ CLI·단일인스턴스│ │ 모니터·DPI·SafeZone │  │ →ring→gate→hit→FSM │  │ 전체화면·가림·   │  │
│  └──────┬───────┘  │ 복원                │  │ + Icon Guard       │  │ 전원·세션·RDP    │  │
│         │          └─────────┬───────────┘  └─────────┬──────────┘  └────────┬────────┘  │
│  ┌──────▼────────────────────▼────────────────────────▼──────────────────────▼────────┐  │
│  │ Event Bus(in-proc, typed) · UiSessionManager(WebView별 구독·상태 재전송, INV-3)     │  │
│  └──────┬───────────────────────────────────────┬─────────────────────────────────────┘  │
│  ┌──────▼──────────────┐               ┌────────▼─────────┐      ┌────────────────────┐  │
│  │ Ephemeris Engine    │               │ IPC Bridge       │      │ Tray / Companion   │  │
│  │ TimeScales · Kepler │               │ 봉투·스키마 검증  │      │ NotifyIcon · 메뉴   │  │
│  │ HorizonsClient      │               │ 라우팅·레이트 제한│      │ Panel/Settings 창   │  │
│  │ SampleStore · Sched │               └────────┬─────────┘      └─────────┬──────────┘  │
│  └──────┬──────────────┘                        │ WebMessage(JSON)         │             │
│  ┌──────▼──────────────┐                        │                          │             │
│  │ Local Cache / DB    │                        │                          │             │
│  │ app.db · cache.db   │                        │                          │             │
│  │ seed.db(ro)·catalog │                        │                          │             │
│  └─────────────────────┘                        │                          │             │
└────────┬────────────────────────────────────────┼──────────────────────────┼─────────────┘
         │ HTTPS (TLS 1.2+)                       ▼                          ▼
         ▼                         ┌───────────────────────────┐  ┌─────────────────────────┐
  ssd.jpl.nasa.gov                 │ WebView2 #Layer (모니터당 1)│  │ WebView2 #Panel/#Settings│
  (Horizons API)                   │ Progman/WorkerW 자식 창 내부 │  │ 독립 top-level 팝업 창    │
                                   │ WebGL2 씬 + DOM HUD/툴팁    │  │ Preact UI(상세·설정·타임) │
                                   └─────────────┬─────────────┘  └────────────┬────────────┘
                                                 └── msedgewebview2.exe (browser/GPU/renderer) ──┘

  Explorer.exe 창 트리:  Progman / WorkerW / SHELLDLL_DefView / SysListView32  ← 레이어 창이 자식으로 삽입됨
```

## 2.6 스레드 모델

| 스레드 | 소유 자원 | 허용 작업 | 금지 |
|---|---|---|---|
| **T-Layer** (STA) | 레이어 창(Explorer 자식), 레이어 WebView 컨트롤러 | 메시지 펌프, WebView 비동기 호출, 메시지 포워딩 | I/O, DB, HTTP, 동기 COM, 락 대기(INV-5) |
| **T-UI** (STA) | 브로드캐스트 수신용 숨김 top-level 창, 트레이, 패널/설정 창과 그 WebView | 창 메시지, 트레이 메뉴, 패널 배치 | 장시간 연산 |
| **T-Input** | Raw Input 싱크 창(또는 LL 훅) | 이벤트를 링 버퍼에 기록 후 즉시 반환 | 할당, 로깅, 락, 예외 |
| **T-InputWorker** | 포인터 FSM, 히트 영역 스냅샷 읽기 | 게이팅, 히트테스트, FSM, T-Layer/T-UI로 게시 | 블로킹 호출 |
| **T-Shell** (STA) | `IFolderView` 등 셸 COM | 아이콘 점유 맵 갱신, UIA 보정 | — |
| **ThreadPool** | 천체력·HTTP·SQLite | 비동기 작업 전부 | UI 스레드 동기 대기 |
| **T-Watchdog** | 하트비트 타이머 | T-Layer/T-UI 응답성 감시, 응급 조치 | — |

- T-Layer와 T-UI를 분리하는 이유: T-Layer의 입력 큐는 Explorer 바탕화면 스레드와 결합된다. 패널·트레이·설정을 다른 스레드에 두면 Explorer가 멈춰도 우리 UI가 살아 있고, 우리 UI가 바빠도 바탕화면에 영향이 없다.
- **구현(1.0.5)**: T-Layer와 T-UI를 한 스레드로 합쳤다. `CoreWebView2Environment` 하나를 레이어와 패널이 함께 쓰려면 같은 스레드에서 만들어야 한다. 그래서 `[V-20]`은 확인할 필요가 없어졌다. 자체 점검에서 잰 이 스레드의 가장 긴 멈춤은 시작할 때 678ms, 그 뒤 108ms였다. 실제 바탕화면에서 아이콘 조작이 끊기면 두 스레드로 다시 나눈다.
- **Watchdog**: T-Layer에 500ms 주기 핑. 2초 무응답 → 경고 로그, 5초 무응답 → `Environment.FailFast`(1.0.6: 덤프는 요청하지 않는다. §8.5.6)(프로세스가 죽으면 커널이 창을 파괴해 Explorer 입력 큐가 풀린다) → Guardian이 복원·재기동.

---

# 3. Windows 11 데스크톱 통합 및 레이어링 엔진 설계

## 3.1 바탕화면 창 계층 — 두 가지 토폴로지

### 3.1.1 레거시 (Windows 11 23H2 이하)

`0x052C` 전송 전:

```
Desktop (#32769)
└─ Progman "Program Manager"
   └─ SHELLDLL_DefView
      └─ SysListView32 "FolderView"        ← 아이콘 + 배경 그리기를 함께 담당
```

`0x052C` 전송 후 (Explorer가 배경과 아이콘을 분리):

```
Desktop (#32769)
├─ WorkerW (A)                              ← top-level. 아이콘 호스트
│  └─ SHELLDLL_DefView
│     └─ SysListView32 "FolderView"
├─ WorkerW (B)                              ← top-level. 배경 표면. Z-order상 (A) 바로 다음  ★ 부모 대상
└─ Progman
```

### 3.1.2 Raised 데스크톱 (Windows 11 24H2 / 25H2 이후) `[V-01]`

```
Desktop (#32769)
└─ Progman  (WS_EX_NOREDIRECTIONBITMAP)
   ├─ SHELLDLL_DefView                      ← 아이콘 (최상위 자식)
   │  └─ SysListView32 "FolderView"
   ├─ [ OrcusSolarSystemWallpaperMachine.Layer 창 (모니터별) ]  ★ 이 사이에 삽입: WS_CHILD | WS_EX_LAYERED(SetParent 뒤에 적용)
   └─ WorkerW                               ← 정적 배경 (최하위 자식)
```

차이의 핵심:

| 항목 | Legacy | Raised |
|---|---|---|
| `SHELLDLL_DefView`의 부모 | top-level `WorkerW (A)` | `Progman` |
| 배경용 `WorkerW` | top-level | `Progman`의 자식 |
| 레이어 창의 부모 | `WorkerW (B)` | `Progman` |
| Z-order 요구 | 부모 안에서 단독 | `DefView` 바로 아래, 자식 `WorkerW` 바로 위 |
| 레이어 창 확장 스타일 | 불필요 | **`SetParent`가 끝난 뒤** `WS_EX_LAYERED` + `SetLayeredWindowAttributes(…, 255, LWA_ALPHA)` 필요 `[V-01]` 확인. 앞에 적용하면 창 표면에는 그려져도 화면에 합성되지 않는다(§3.3) |
| 근거 | — | `Progman`이 리디렉션 비트맵 없이 합성되므로 자식이 자체 표면을 가져야 그려진다 |

## 3.2 탐지·바인딩 알고리즘

### 3.2.1 원칙

1. **기능 탐지 우선**: 빌드 번호(`RtlGetVersion`)는 로그와 동률 판정 힌트로만 쓴다.
2. **순서**: Raised 판정 → Legacy 판정 → Unsplit 폴백 → 실패(Degraded).
3. **멱등**: 탐지·바인딩은 몇 번을 호출해도 같은 결과여야 한다(재바인딩 경로와 공유).
4. 모든 `SendMessage`는 `SendMessageTimeout(SMTO_ABORTIFHUNG)`로 호출한다(INV-5).

### 3.2.2 의사코드

```text
function ProbeDesktop() -> DesktopBinding
    progman ← FindWindow("Progman", null)
    if progman == 0: return Fail(NoShell)                 // Explorer 미기동 → WaitingShell

    b ← Detect(progman)                                    // 이미 분리된 상태일 수 있음
    if b.ok: return b

    for (w, l) in [(0xD, 0x1), (0xD, 0x0), (0x0, 0x0)]:    // 미문서화 메시지: 변형을 순서대로 시도
        SendMessageTimeout(progman, 0x052C, w, l, SMTO_NORMAL | SMTO_ABORTIFHUNG, 1000ms)
        repeat 3 times, 100ms 간격:
            b ← Detect(progman)
            if b.ok: return b
    return Detect(progman) or Fail(NoWallpaperHost)


function Detect(progman) -> DesktopBinding
    explorerPid ← pid(progman)

    // ① Raised (24H2+)
    defView ← FindWindowEx(progman, 0, "SHELLDLL_DefView", null)
    childWk ← FindWindowEx(progman, 0, "WorkerW", null)
    if defView != 0 and childWk != 0:
        return Raised { parent: progman, above: defView, below: childWk,
                        listView: FindWindowEx(defView, 0, "SysListView32", null) }

    // ② Legacy
    iconsHost ← 0; wallpaperWk ← 0
    EnumWindows(top =>
        if class(top) == "WorkerW" and pid(top) == explorerPid
           and FindWindowEx(top, 0, "SHELLDLL_DefView", null) != 0:
               iconsHost   ← top
               wallpaperWk ← FindWindowEx(0, top, "WorkerW", null)   // Z-order상 다음 top-level WorkerW
    )
    if iconsHost != 0 and wallpaperWk != 0
       and pid(wallpaperWk) == explorerPid and IsWindowVisible(wallpaperWk)
       and rect(wallpaperWk) ⊇ virtualScreenRect:
        dv ← FindWindowEx(iconsHost, 0, "SHELLDLL_DefView", null)
        return Legacy { parent: wallpaperWk, iconsHost, defView: dv,
                        listView: FindWindowEx(dv, 0, "SysListView32", null) }

    // ③ Unsplit: 0x052C가 효과 없음 (배경 이미지 표시 끔, 고대비 등)
    if defView != 0 and childWk == 0:
        return Unsplit { parent: progman, above: defView }

    return Fail(UnknownTopology)
```

### 3.2.3 폴백 순서와 Z-order 보장

| 단계 | 토폴로지 | 부모 | 삽입 위치 | 레이어 스타일 | 성공 판정 |
|---|---|---|---|---|---|
| F1 | Raised | `Progman` | `SetWindowPos(layer, insertAfter = DefView)` 후 `SetWindowPos(childWorkerW, insertAfter = layer)` | `WS_CHILD\|WS_VISIBLE\|WS_DISABLED\|WS_CLIPCHILDREN`, `WS_EX_LAYERED\|WS_EX_NOACTIVATE` | 자식 열거 순서 = `[DefView, layer…, WorkerW]` + 화면 캡처 픽셀 검증 |
| F2 | Legacy | `WorkerW (B)` | 부모 내 `HWND_TOP` | `WS_CHILD\|WS_VISIBLE\|WS_DISABLED\|WS_CLIPCHILDREN`, `WS_EX_NOACTIVATE` | `GetParent(layer) == WorkerW(B)` + 픽셀 검증 |
| F3 | Unsplit | `Progman` | `DefView` 바로 아래 | F1과 동일 | 픽셀 검증(리스트뷰가 배경을 불투명하게 칠하면 실패) |
| F4 | Degraded | 없음 | — | — | 레이어 없음. 트레이 경고 + 5분 주기 재탐지. 사용자가 승인하면 **정적 스냅샷 모드**(§3.2.4) |

- **픽셀 검증**: 바인딩 직후 UI가 화면 4개 지점에 알려진 색(프레임 0의 보정 마커)을 그리고, Host가 `BitBlt`로 데스크톱 DC의 해당 좌표를 읽어 일치 여부 확인(가려진 좌표는 건너뜀). 3회 재시도 후 불일치면 다음 폴백으로.
- **Raised Z-order 불변식(H4)**: `Progman` 자식을 `GetWindow(GW_CHILD)` → `GW_HWNDNEXT`로 순회했을 때 `index(DefView) < index(layer_i) < index(WorkerW)`.
- 다중 모니터에서 레이어 창이 여러 개면 서로의 순서는 무관(영역이 겹치지 않음).

### 3.2.4 정적 스냅샷 모드 (최종 폴백, 옵트인)

미래의 Windows 업데이트가 두 토폴로지를 모두 무효화할 경우의 탈출구.

- 숨김 WebView로 씬을 렌더 → `CapturePreviewAsync(PNG)` → `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\snapshot\wall.png` → `IDesktopWallpaper::SetWallpaper(monitorId, path)`. 갱신 주기 10분.
- 진입 전 `IDesktopWallpaper`로 모니터별 원래 경로·위치·배경색·슬라이드쇼 여부를 `restore_state.json`에 백업, 종료/복원 시 그대로 되돌린다.
- 이 모드에서는 Hover/Click 비활성(트레이 메뉴와 설정만 사용 가능).
- 사용자 배경화면 설정을 바꾸는 유일한 기능이므로 **자동 전환하지 않고** 트레이 알림에서 승인받는다(INV-6).

**구현(1.0.6)**: 위 모드는 만들지 않았다. 사용자의 배경 설정을 바꾸는 유일한 기능인데, 아래 폴백으로도 빈 화면이 남지 않아 v1.1로 미뤘다. 지금의 폴백은 배경 설정을 건드리지 않는다. WebView2를 시작하지 못하거나 화면 프로세스가 5분 안에 세 번 죽으면, 레이어 창이 `run\snapshot.png`에 남긴 마지막 화면을 직접 그리고 5분마다 다시 시도한다. 결합 자체가 실패하면 레이어를 없애 원래 바탕화면을 그대로 두고 1·2·4·8·16초 뒤, 그다음은 5분마다 다시 시도한다.

## 3.3 레이어 창 및 WebView2 컨트롤러 사양

| 항목 | 값 | 이유 |
|---|---|---|
| 창 클래스 | `OrcusSolarSystemWallpaperMachine.Layer` (`CS_OWNDC` 없음, 배경 브러시 = 기준색 `#05060A`) | WebView 미표시 순간에도 흰 깜박임 없음 |
| 생성 절차 | ① `WS_POPUP` 숨김으로 생성 → ② 스타일을 `WS_CHILD`로 교체 → ③ `SetParent` → ④ (Raised) `WS_EX_LAYERED` 설정 + `SetLayeredWindowAttributes(0, 255, LWA_ALPHA)` → ⑤ `SetWindowPos`(위치·Z-order) → ⑥ 표시 → ⑦ `RedrawWindow(RDW_INVALIDATE\|RDW_ERASE\|RDW_ALLCHILDREN\|RDW_UPDATENOW)`로 배경까지 다시 그리기 | `SetParent`로 top-level을 자식으로 바꿀 때의 문서화된 스타일 전환 순서. **③과 ④의 순서는 바꿀 수 없다.** 25H2 실측에서 ④를 먼저 하면 화면 픽셀 0/16(합성 누락), ③ 뒤에 하면 16/16이었다. 이미 앞에서 적용했다면 다시 그리거나 같은 스타일을 다시 넣어도 낫지 않고, 스타일을 뗐다가 다시 붙여야 한다. 스타일이 바뀌면 표면이 새로 생기므로 ⑦이 없으면 빈 창이 남는다 |
| `app.manifest` | 레이어 창을 만드는 실행 파일마다 `supportedOS`(Windows 10/11 GUID `{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}`) 선언 **필수** | 선언이 없으면 자식 창의 `WS_EX_LAYERED`가 받아들여지지 않고 `SetLayeredWindowAttributes`가 오류 87로 실패한다 |
| `WS_DISABLED` | 항상 설정 | 비활성 창은 히트테스트에서 제외되어 마우스 입력이 부모(=바탕화면)로 간다. 레이어가 실제 입력을 받는 일이 없게 하는 이중 안전장치(INV-1) `[V-03]` |
| 좌표 | `MapWindowPoints(HWND_DESKTOP, parent, &monitorRect, 2)` | 가상 화면 원점이 음수인 배치(주 모니터 왼쪽/위에 보조 모니터)에서도 정확 |
| WebView 컨트롤러 | 부모 = 레이어 창, `Bounds = (0,0,w,h)` 물리 픽셀, `BoundsMode = UseRawPixels`, `ShouldDetectMonitorScaleChanges = true` | 혼합 DPI 대응 |
| 배경색 | `DefaultBackgroundColor = #FF05060A` (불투명) | 로드 전 흰 화면 방지 |
| 포커스 | 컨트롤러에 `MoveFocus` 호출 금지, 탭 정지 없음 | 포커스 탈취 방지 |
| 브라우저 인자 | `--disable-features=CalculateNativeWinOcclusion` `[V-05]` | Explorer 자식으로 들어간 창을 Chromium이 "가려짐"으로 오판해 rAF를 멈추는 것을 방지. 가림 판단은 M-POLICY가 직접 수행 |
| 설정 | §8.5.2 표(DevTools·컨텍스트 메뉴·줌·자동완성 등 전부 off) | 공격 표면·불필요 기능 제거 |

## 3.4 Explorer 재시작 감지 및 재바인딩 상태 머신

### 3.4.1 감지 신호

| 신호 | 수신 방법 | 의미 |
|---|---|---|
| `TaskbarCreated` | `RegisterWindowMessage("TaskbarCreated")`, T-UI의 숨김 **top-level** 창에서 수신(메시지 전용 창은 브로드캐스트를 받지 못함) | 셸(작업 표시줄) 재생성 완료 → 재바인딩 트리거, 트레이 아이콘 재등록 |
| Explorer 프로세스 종료 | `OpenProcess(SYNCHRONIZE)` + `RegisterWaitForSingleObject` | 즉시 `ShellLost` 전이(가장 빠른 신호) |
| 레이어 창 `WM_NCDESTROY` (우리가 요청하지 않음) | 레이어 WndProc | 부모가 파괴되어 자식이 연쇄 파괴됨 → WebView 컨트롤러 폐기 대상 `[V-14]` |
| 헬스 체크 실패 | 5초 타이머(가시 상태에서만) | 부모 교체, Z-order 뒤섞임, 위치 불일치 |
| `WM_DISPLAYCHANGE`, `WM_SETTINGCHANGE` | 숨김 top-level 창 | Explorer가 WorkerW를 재생성했을 수 있음 → 검증 |

### 3.4.2 상태 전이

```
                    Start
                      │
                      ▼
   ┌──────────────► Probing ──ProbeOk(F1|F2|F3)──► Binding ──BindOk──► Bound ◄────────────┐
   │                  │                              │                   │                │
   │              ProbeFail                       BindFail          HealthFail(repairable)│
   │                  │                              │                   │                │
   │                  ▼                              ▼                   ▼                │
   │   WaitingShell ◄─(NoShell)      Backoff(n) ◄────┘                Repairing ──ok──────┘
   │        │                            │                               │
   │  TaskbarCreated /             타이머 만료                         fail×3
   │  Progman 발견(500ms 폴링)           │                               │
   │        │                            ▼                               ▼
   └────────┴──────────────────────── Probing ◄──────────────────── ShellLost ◄── ExplorerExited
                                         │                              ▲          LayerDestroyed
                                     실패 누적 ≥ 6                       │
                                         ▼                              │
                                     Degraded ──5분 주기 재탐지───────────┘

   모든 상태 ──Shutdown──► ShuttingDown ──► Restored(종료)
   Bound ◄──► PolicyHidden (M-POLICY 요청: 레이어 숨김/딥슬립. 바인딩 자체는 유지)
```

| 상태 | 진입 동작 | 이탈 조건 |
|---|---|---|
| `Probing` | `ProbeDesktop()` | 결과에 따라 |
| `Binding` | 모니터별 레이어 창 생성·삽입, 컨트롤러 생성, 픽셀 검증 | 성공/실패 |
| `Bound` | `layer.lock` 기록, 헬스 타이머 시작, UI 세션 초기 상태 전송 | 헬스 실패·셸 소실·종료 |
| `Repairing` | 수리 순서: Z-order 재정렬 → 위치 재설정 → 재부모화 → 전체 재바인딩 | 성공/3회 실패 |
| `ShellLost` | 컨트롤러 `Close()`, 레이어 창 핸들 무효화, 입력 감지 일시 중지, 패널 닫기 | 즉시 `WaitingShell` |
| `WaitingShell` | `TaskbarCreated` 대기 + `FindWindow("Progman")` 500ms 폴링(최대 5초 간격까지 백오프). 발견 후 **1.5초 안정화 대기** | 셸 발견 |
| `Backoff(n)` | 대기 `min(30s, 0.5s × 2ⁿ)` | 타이머 |
| `Degraded` | 트레이 경고(1회), 5분 주기 재탐지 | 탐지 성공 |

- 복구 목표(K6): `TaskbarCreated` 수신부터 첫 프레임까지 ≤ 5초.
- Explorer 재시작 후에는 브라우저 프로세스는 살아 있으므로(같은 Environment 재사용) 새 컨트롤러 생성 + 페이지 재로드만 필요(Est. 300~600ms). UI 상태는 `UiSessionManager`가 전부 재전송(INV-3).

### 3.4.3 헬스 체크 불변식

| ID | 검사 | 실패 시 수리 |
|---|---|---|
| H1 | `IsWindow(parent) && IsWindow(layer)` | 전체 재바인딩 |
| H2 | `GetAncestor(layer, GA_PARENT) == parent` | 재부모화 |
| H3 | `IsWindowVisible(layer)` (정책 숨김 제외) | `ShowWindow(SW_SHOWNA)` |
| H4 | (Raised) `DefView` < `layer` < `WorkerW` 순서 | Z-order 재정렬 |
| H5 | 레이어 사각형 == 모니터 사각형(부모 좌표 변환) | 위치 재설정 |
| H6 | `Detect()` 재실행 결과의 토폴로지·핸들이 캐시와 동일 | 전체 재바인딩 |
| H7 | 부모 안에 **타 프로세스 소유** 자식이 우리 위를 덮고 있지 않음 | 경고 로그(타 라이브 배경화면 앱 충돌, §3.8) |

헬스 체크 비용: `FindWindowEx`·`GetWindow` 수 회(Est. < 50µs). 가시 상태에서 5초 주기, 가림/전체화면 상태에서는 중지.

## 3.5 다중 모니터, DPI, 해상도 변경

### 3.5.1 DPI 인식

- 매니페스트: `<dpiAwareness>PerMonitorV2</dpiAwareness>`, `<dpiAware>true/pm</dpiAware>`(하위 호환), `longPathAware`, `supportedOS`(Win10/11 GUID). `supportedOS`는 Raised 구조에서 레이어 자식 창을 쓰기 위한 필수 조건이다(§3.3). WinForms를 쓰는 실행 파일은 DPI 항목을 매니페스트가 아니라 `ApplicationHighDpiMode`로 선언한다(경고 WFO0003).
- 교차 프로세스 부모-자식의 DPI 컨텍스트: `GetWindowDpiAwarenessContext(progman)`을 기동 시 로그로 남긴다. Explorer가 PMv2면 가상화 없음 `[V-04]`. 다르면 레이어 스레드에서 `SetThreadDpiHostingBehavior(DPI_HOSTING_BEHAVIOR_MIXED)` 적용 후 자식 생성.
- Host↔UI 좌표 규약: **모든 IPC 좌표는 모니터 레이어 창 클라이언트 기준 물리 픽셀**. 배율(`scale`)은 별도 필드로 전달. UI 내부 계산은 CSS px(= 물리 px / scale).

### 3.5.2 모니터 토폴로지 관리

```text
MonitorTopology.Refresh():
    monitors ← EnumDisplayMonitors → GetMonitorInfo(MONITORINFOEX) + GetDpiForMonitor(MDT_EFFECTIVE_DPI)
    key(m)   ← szDevice + "#" + hash(EDID 제조사/제품/시리얼 from QueryDisplayConfig)   // 포트가 바뀌어도 동일 모니터 인식
    diff     ← compare(previous, monitors)  → { added, removed, changed(rect|dpi|primary|rotation) }
    return diff
```

| 모드(`layout.monitors`) | 동작 | 비용 |
|---|---|---|
| `primary` (기본) | 주 모니터에만 레이어. 다른 모니터는 원래 배경화면 유지 | 렌더러 1 |
| `all` | 모니터마다 독립 레이어·독립 씬(각자 Safe Zone·해상도·DPI) | 모니터당 렌더러 +1 (Est. +60~80MB) |
| `span` | 가상 화면 전체에 단일 레이어. **모든 모니터 DPI 배율이 같을 때만** 허용, 아니면 `all`로 자동 강등하고 설정 창에 사유 표시 | 렌더러 1, 백버퍼 큼 |

### 3.5.3 변경 이벤트 처리

| 이벤트 | 디바운스 | 처리 |
|---|---|---|
| `WM_DISPLAYCHANGE` | 500ms | `MonitorTopology.Refresh()` → diff 적용 → 헬스 체크 → `host.layout.sync` 재전송 |
| `WM_DPICHANGED_AFTERPARENT` (레이어) / `WM_DPICHANGED` (패널) | 즉시 | 컨트롤러 Bounds 재설정, `RasterizationScale` 확인, 히트 영역 무효화 |
| `WM_SETTINGCHANGE` (`SPI_SETWORKAREA`, `"ImmersiveColorSet"`, `"intl"`) | 300ms | Safe Zone 재계산 / 테마 동기화 / 로케일·시간대 재평가 |
| `WM_DEVICECHANGE` (모니터 도착/제거) | 1000ms | `WM_DISPLAYCHANGE`가 뒤따르지 않으면 강제 Refresh |

diff 적용 규칙: `removed` → 해당 레이어 창·컨트롤러 폐기, 그 모니터에 있던 패널은 주 모니터로 이동. `added` → 모드가 `all`이면 생성. `changed` → 위치·크기 재설정(컨트롤러 재사용). 주 모니터 변경 → `primary` 모드면 레이어를 새 주 모니터로 이동.

## 3.6 전원·세션·가상 데스크톱 정책

| 이벤트 | 수신 | 정책 |
|---|---|---|
| `PBT_APMSUSPEND` | `WM_POWERBROADCAST` | 진행 중 HTTP 취소, DB 체크포인트, 입력 감지 해제, 타이머 정지 |
| `PBT_APMRESUMEAUTOMATIC` / `RESUMESUSPEND` | 〃 | 2초 지연 후: 시계 불연속 검사(§5.4.4) → 헬스 체크 → 모니터 Refresh → 정책 재평가 → 즉시 1프레임(현재 시각으로 스냅, 애니메이션 없음) |
| `GUID_CONSOLE_DISPLAY_STATE` (off/on/dim) | `RegisterPowerSettingNotification` | off → `DisplayOff`(렌더 0, 30초 후 WebView 일시 중단), on → 복귀 |
| `GUID_ACDC_POWER_SOURCE`, 절전 모드 상태 GUID `[V-18]`, `GUID_BATTERY_PERCENTAGE_REMAINING` | 〃 | `BatterySaver`/`OnBattery` 상태 전이(§8.2) |
| `WTS_SESSION_LOCK/UNLOCK` | `WTSRegisterSessionNotification` | 잠금 → 렌더 0·입력 해제, 해제 → 복귀 |
| `WTS_REMOTE_CONNECT/DISCONNECT`, `SM_REMOTESESSION` | 〃 | `RemoteSession` 상태: 온디맨드 정적 프레임, 전환 애니메이션 없음, FPS 상한 10 |
| `WM_ENDSESSION` / `WM_QUERYENDSESSION` | 숨김 top-level 창 | 즉시 정상 종료 경로(복원 포함, 2초 예산) |

**가상 데스크톱**: 바탕화면 창(`Progman`/`WorkerW`)은 모든 가상 데스크톱이 공유하므로 레이어는 자동으로 모든 데스크톱에 보인다(데스크톱별 다른 씬은 Non-Goal). 패널은 top-level이라 열린 데스크톱에 속한다. 포그라운드 변경 시점에 `IVirtualDesktopManager::IsWindowOnCurrentVirtualDesktop(panel)`이 false면: 고정 안 된 패널은 닫고, 고정된 패널은 숨김→재표시로 현재 데스크톱에 다시 나타나게 한다(문서화된 API만 사용).

**바탕화면 보기(Win+D)/Peek**: 레이어는 바탕화면의 일부라 영향 없음. 고정 패널은 `WS_EX_TOPMOST`이므로 유지, 비고정 패널은 포그라운드 변경으로 닫힘.

## 3.7 종료·크래시 시 복원 안전장치

### 3.7.1 정상 종료 시퀀스 (`ShuttingDown`, 예산 2초)

```text
1. 입력 감지 해제 (RIDEV_REMOVE / UnhookWindowsHookEx)
2. 패널·설정 창 닫기, 트레이 아이콘 제거, 앱바/WTS/전원 알림 등록 해제
3. 레이어 WebView 컨트롤러 Close()
4. 레이어 창 ShowWindow(SW_HIDE) → SetParent(layer, NULL) → DestroyWindow
5. 배경 다시 그리기(단계적):
     a) RedrawWindow(parent, NULL, NULL, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW)
     b) 잔상이 남는 환경이면: SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, NULL, SPIF_UPDATEINIFILE)
        → pvParam=NULL은 레지스트리에 등록된 현재 배경을 다시 적용(설정값을 바꾸지 않음)  [V-17]
6. (정적 스냅샷 모드였다면) restore_state.json으로 IDesktopWallpaper 원복
7. layer.lock 삭제, 뮤텍스 해제, 로그 플러시
```

- 5a만으로 충분한지 5b가 필요한지는 토폴로지별로 Phase 0에서 확정 `[V-17]`. 기본 구현은 5a 후 픽셀 검증, 실패 시 5b.
- 슬라이드쇼·Spotlight 배경을 쓰는 사용자를 위해 `IDesktopWallpaper::SetWallpaper`로 "되돌리기"는 하지 않는다(사진 모드로 바뀌어 버림).

### 3.7.2 비정상 종료 대비 — 4중 방어

| 계층 | 메커니즘 | 커버하는 경우 |
|---|---|---|
| L1 프로세스 내부 | `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`, `SetUnhandledExceptionFilter`에서 3.7.1의 4~5단계를 최선 노력으로 실행 | 관리 예외, 일부 네이티브 예외 |
| L2 **Guardian** | Host 프로세스 핸들을 대기. 종료 코드가 0이 아니거나 `layer.lock`이 남아 있으면: ① 5a→5b 실행 ② 정적 스냅샷 모드였다면 원복 ③ 크래시 루프 한도(10분 내 3회) 안에서 Host 재기동(`--recovered`) ④ 한도 초과 시 재기동 중단 + 다음 실행을 안전 모드로 표시 | 강제 종료, FailFast, 스택 오버플로, 드라이버발 크래시 |
| L3 잠금 파일 | `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\run\layer.lock` = `{pid, startTime, topology, parentHwnd, layerHwnds, snapshotMode}`. 기동 시 낡은 잠금(해당 PID가 없거나 시작 시각 불일치)이 있으면 **바인딩 전에** 복원 루틴 실행 | Guardian까지 죽은 경우, 정전 |
| L4 수동 복구 | `OrcusSolarSystemWallpaperMachine.App.exe --restore`(실행 중이면 끝내고 복원만 수행), `Restore-Desktop.ps1`(앱이 없거나 실패하면 Windows에 배경을 다시 읽도록 요청), `Remove-OrcusSolarSystemWallpaperMachine.ps1`(자동 시작 항목과 자료 제거), 트레이 메뉴 "바탕화면에 다시 붙이기" | 사용자 개입 |

Host 창이 파괴되면 창 계층 자체는 커널이 정리한다(자식 창은 프로세스 종료 시 파괴). 따라서 크래시 후 남는 잔재는 "배경 표면의 마지막 프레임 잔상"뿐이고, 위 복원의 실질 작업은 배경 다시 그리기다.

### 3.7.3 Guardian 사양

```text
OrcusSolarSystemWallpaperMachine.Guardian.exe --watch <pid> [--portable]        // 1.0.5: 상주 앱이 자신의 번호를 넘겨 시작한다. 1.0.6: 아래의 덤프 변수는 설정하지 않는다(§8.5.6)

main:
    mutex "Local\OrcusSolarSystemWallpaperMachine.Guardian.{guid}" 획득 실패 → 종료
    env: DOTNET_DbgEnableMiniDump=1, DOTNET_DbgMiniDumpType=1,
         DOTNET_DbgMiniDumpName=%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\dumps\host_%p_%t.dmp   // 관리 크래시 덤프
    loop:
        h ← CreateProcess(host, args)
        WaitForSingleObject(h, INFINITE)
        code ← GetExitCodeProcess(h)
        if code == 0 and !exists(layer.lock): exit                 // 사용자가 정상 종료
        RestoreDesktop()                                            // §3.7.1의 5단계 + 스냅샷 원복
        record crash(time, code) → crashes.json
        if crashesWithin(10min) ≥ 3: write safe_mode.flag; exit
        sleep(2s × 2^(연속 크래시 수))
        args ← ["--recovered"]
```

- 의존성: Win32 P/Invoke만(COM·WebView2·SQLite 없음) → Native AOT 적합. 목표 Private WS < 5MB, CPU 0%(커널 대기).
- 안전 모드(`safe_mode.flag` 존재 시 Host 동작): 레이어 바인딩·입력 감지 없이 트레이만 띄우고 "이전 실행이 반복 종료됨" 알림 + 로그 폴더 열기 + "다시 시도" 제공.
- 덤프 보존: 최근 5개, 합계 200MB 상한. 1.0.6에서는 WebView2가 스스로 남기는 화면 프로세스 덤프에 적용한다.

## 3.8 타 라이브 배경화면 앱과의 충돌

- 바인딩 시 부모 창의 자식 중 **Explorer도 우리도 아닌 프로세스** 소유 창이 있으면 `layer.conflict` 로그와 트레이 알림 1회("다른 라이브 배경화면 앱이 감지됨. 동시에 사용하면 한쪽이 가려질 수 있음").
- 자동으로 상대 창을 숨기거나 Z-order를 다투지 않는다(무한 경쟁 방지). H7 위반이 1분 내 3회 반복되면 Z-order 수리를 중단하고 사용자 선택을 기다린다.

## 3.9 M-LAYER가 구독하는 메시지/이벤트 총람

| 소스 | 메시지/이벤트 | 수신 스레드 | 핸들러 |
|---|---|---|---|
| 브로드캐스트 | `TaskbarCreated` | T-UI | `ShellWatcher.OnTaskbarCreated` → 재바인딩, 트레이 재등록 |
| 브로드캐스트 | `WM_DISPLAYCHANGE`, `WM_SETTINGCHANGE`, `WM_TIMECHANGE`, `WM_DEVICECHANGE` | T-UI | 디바운스 후 각 서비스로 게시 |
| 등록 알림 | `WM_POWERBROADCAST`, `WM_WTSSESSION_CHANGE` | T-UI | M-POLICY |
| 앱바 | `ABN_FULLSCREENAPP`, `ABN_POSCHANGED`, `ABN_STATECHANGE` | T-UI | M-POLICY / Safe Zone |
| WinEvent(out-of-context) | `EVENT_SYSTEM_FOREGROUND`, `MOVESIZEEND`, `MINIMIZESTART/END`, `EVENT_OBJECT_SHOW/HIDE/CLOAKED/UNCLOAKED`(top-level 한정) | T-UI | 가림 계산, 패널 라이트 디스미스 |
| 프로세스 대기 | Explorer 종료 | ThreadPool → T-UI 게시 | `ShellLost` |
| 레이어 창 | `WM_NCDESTROY`, `WM_DPICHANGED_AFTERPARENT`, `WM_WINDOWPOSCHANGED` | T-Layer | 상태 머신 이벤트 |

---

# 4. 마우스 인터랙션 라우팅 & 바탕화면 아이콘 공존 설계

## 4.1 구조적 제약과 해결 원리

**제약**: 레이어 창은 `SHELLDLL_DefView`/`SysListView32`보다 Z-order가 낮다. 바탕화면 위의 모든 마우스 메시지는 리스트뷰가 받고, 레이어에는 `WM_MOUSEMOVE` 하나 오지 않는다. 리스트뷰는 타 프로세스 소유라 메시지를 가로챌 정당한 방법이 없다.

**해결 원리** — 세 문장으로 요약된다.

1. **입력은 시스템 차원에서 "곁눈질"한다**(Raw Input 싱크). 이벤트는 원래 수신자(바탕화면)에게 그대로 간다(INV-1).
2. **의미 판정은 Host가 한다.** UI가 발행한 히트 영역 표와 커서 좌표로 "어느 천체 위인가"를 네이티브에서 판정하고, UI에는 `hoverEnter(orcus)` 같은 **의미 이벤트**만 보낸다. 빈 바탕화면 위 마우스 이동은 WebView를 깨우지 않는다.
3. **실제 상호작용이 필요한 UI는 진짜 창으로 띄운다.** 상세 패널은 독립 팝업 창이라 포커스·스크롤·키보드를 정상적으로 받는다.

이 구조에서 오탐의 최악 결과는 "바탕화면도 반응하고 우리도 반응한다"이고, "바탕화면이 반응하지 않는다"는 발생 경로가 없다.

## 4.2 입력 파이프라인 아키텍처

```
 물리 마우스
     │
     ▼
 Windows 입력 스택 ───────────────────────────────► 원래 수신 창(바탕화면/앱)   ← 변경 없음
     │ (사본)
     ▼
┌─────────────────────────── T-Input ───────────────────────────┐
│ IInputSource                                                   │
│   ├─ RawInputSource  : WM_INPUT → GetRawInputData → GetCursorPos│
│   └─ LowLevelHookSource(폴백): WH_MOUSE_LL 콜백                 │
│ 할 일: InputEvent{type,x,y,tick,flags} 24바이트를 링 버퍼에 쓰고 │
│        SetEvent(wake) 후 즉시 반환. 그 외 아무것도 하지 않음.    │
└───────────────┬────────────────────────────────────────────────┘
                │ SPSC 락프리 링 버퍼 (용량 1024, 덮어쓰기 금지·이동 이벤트만 병합)
                ▼
┌──────────────────────── T-InputWorker ─────────────────────────┐
│ ① 병합(Coalesce): 연속 Move는 최신 1건만, 버튼 이벤트는 전부 보존 │
│ ② 게이팅 체인 G0→G5 (§4.5)                                      │
│ ③ 히트테스트: HitRegionSnapshot(불변, volatile 교체) O(N≤64)     │
│ ④ 포인터 FSM (§4.7) → 의미 이벤트                               │
└───────┬───────────────────────────────┬────────────────────────┘
        │ PostMessage(T-Layer)          │ PostMessage(T-UI)
        ▼                               ▼
  host.pointer.event → 레이어 WebView   PanelController.Open/Close → 패널 창
  (하이라이트·툴팁)                       (상세 패널·클러스터 선택)
```

## 4.3 입력 백엔드 비교와 결정

| 기준 | Raw Input (`RIDEV_INPUTSINK`) | `WH_MOUSE_LL` | 폴링(`GetCursorPos`+`GetAsyncKeyState`) | Explorer 서브클래싱/인젝션 |
|---|---|---|---|---|
| 입력 체인 개입 | **없음**(사본 수신) | 있음(콜백 반환까지 시스템 입력 대기) | 없음 | 있음 |
| 타임아웃/묵시 해제 위험 | 없음 | 있음(`LowLevelHooksTimeout`, 기본 300ms. 초과 시 이벤트 건너뜀, 반복 시 훅 묵시 제거) | 없음 | — |
| 관리 코드 GC 정지의 영향 | 우리 프로세스에만 | **시스템 전체 마우스 지연으로 전파** | 없음 | — |
| 버튼 전이 정확도 | 정확(플래그 제공) | 정확 | 짧은 클릭 유실 가능 | 정확 |
| 좌표 | 상대 이동(절대 좌표는 `GetCursorPos`로 취득) | 절대 좌표 제공 | 절대 좌표 | 절대 좌표 |
| 이벤트 삼키기 | 불가 | 가능 | 불가 | 가능 |
| 안티치트/AV 인상 | 가장 평범(모든 게임이 사용) | 흔하지만 일부 안티치트가 주시 | 평범 | **고위험** |
| 권한 | 일반 | 일반(높은 무결성 창의 입력은 수신 불가) | 일반 | 인젝션 필요 |
| 결정 | **1순위(기본)** | 2순위(폴백) | 자가 진단·훅 생존 확인용 보조 | **금지(INV-2)** |

이벤트를 삼킬 수 없다는 Raw Input의 "한계"는 INV-1 하에서는 한계가 아니다.

### 4.3.1 Raw Input 백엔드 사양

```text
RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02 /*mouse*/,
                 dwFlags = RIDEV_INPUTSINK, hwndTarget = hInputSink }   // 메시지 전용 창
WM_INPUT:
    buf ← stackalloc 48 bytes                       // RAWINPUTHEADER(24) + RAWMOUSE(24), 힙 할당 없음
    GetRawInputData(lParam, RID_INPUT, buf, &size, sizeof(RAWINPUTHEADER))
    flags ← raw.mouse.usButtonFlags
    if flags & (LEFT_DOWN | LEFT_UP | RIGHT_DOWN | RIGHT_UP | MIDDLE_DOWN | MIDDLE_UP):
        GetCursorPos(&pt); ring.Write(Button, pt, tick, MapSwap(flags))
    else if raw.mouse.lLastX != 0 or lLastY != 0 or (usFlags & MOUSE_MOVE_ABSOLUTE):
        if tick - lastMoveTick ≥ 8ms: GetCursorPos(&pt); ring.Write(Move, pt, tick)   // ≤ 125Hz로 솎음
        else: pendingMove ← true                     // 후행 타이머(8ms)가 마지막 위치를 보장
    DefWindowProc(...)                               // WM_INPUT 정리 규약
```

- **버튼 스왑**: Raw Input은 물리 버튼을 보고하므로 `GetSystemMetrics(SM_SWAPBUTTON)`이 참이면 좌/우를 교환(`MapSwap`). `WM_SETTINGCHANGE`에서 재평가.
- **고폴링 마우스(1000~8000Hz)**: 이동 이벤트는 8ms 창으로 솎아 링 버퍼 유입을 125Hz로 제한. `WM_INPUT` 자체의 깨우기 비용은 남으므로, 바탕화면이 어느 모니터에서도 보이지 않으면 등록을 해제한다(§8.2).
- **자가 진단**: 등록 후 3초 동안 `GetCursorPos` 변화가 있는데 `WM_INPUT`이 0건이면 백엔드 실패로 판정 → 폴백 `[V-06]`.

### 4.3.2 `WH_MOUSE_LL` 폴백 백엔드 사양 (타임아웃 방지 설계)

| 규칙 | 내용 |
|---|---|
| 전용 스레드 | 훅 설치·`GetMessage` 루프만 수행. 우선순위 `THREAD_PRIORITY_HIGHEST` |
| 콜백 본문 | `if (nCode == HC_ACTION) { ring.TryWrite(evt); SetEvent(wake); } return CallNextHookEx(...)` — **이것이 전부** |
| 콜백 형태 | `[UnmanagedCallersOnly]` 정적 함수 포인터. 델리게이트 마셜링·GC 핸들 수명 문제 제거 |
| 금지 | 힙 할당, 로깅, 락, 예외 발생 가능 코드, P/Invoke(링 버퍼 쓰기와 `SetEvent` 제외) |
| GC 대책 | Workstation Concurrent GC, `GCLatencyMode.SustainedLowLatency`, Host 전체 할당률 예산(유휴 시 < 50KB/s) |
| 예산 | 콜백 p99 ≤ 50µs, 최악 ≤ 5ms (타임아웃 300ms 대비 60배 여유) |
| 묵시 해제 감지 | 1Hz로 `GetCursorPos` 변화와 마지막 콜백 시각을 비교. 커서는 움직였는데 2초간 콜백 0건 → 훅이 제거된 것으로 보고 재설치(1분 내 3회 한도, 초과 시 입력 기능 비활성 + 트레이 경고) |
| 링 버퍼 포화 | 쓰기 실패 시 Move는 버리고, Button은 예약 슬롯(전체의 1/8)에 기록. 그래도 실패하면 드롭 카운터 증가 |
| 강화 옵션(v1.1) | 콜백을 순수 C 네이티브 심(shim) DLL로 이전해 GC와 완전 분리 |

### 4.3.3 링 버퍼 사양

```csharp
[StructLayout(LayoutKind.Sequential, Size = 24)]
struct InputEvent { public int X, Y; public uint Tick; public ushort Type; public ushort Flags; public long Reserved; }

sealed class SpscRingBuffer            // 단일 생산자(T-Input) / 단일 소비자(T-InputWorker)
{
    const int Capacity = 1024;         // 2의 거듭제곱, 인덱스는 mask 연산
    InputEvent[] _slots;               // 사전 할당, 이후 할당 없음
    PaddedLong _head, _tail;           // 캐시 라인 분리(false sharing 방지), Volatile.Read/Write
    public bool TryWrite(in InputEvent e);     // wait-free
    public int  Drain(Span<InputEvent> dst);   // 소비자가 일괄 인출
}
```

소비자는 `WaitHandle.WaitAny([wake, shutdown])`로 대기하고, 깨어나면 버퍼를 전부 비운 뒤 Move를 병합한다. 유휴 시 깨어남 0회.

## 4.4 히트 영역 동기화

- UI(레이어)는 천체의 화면 좌표가 **1px 이상 변하거나 집합이 바뀔 때만** `ui.hitRegions.sync`를 보낸다(실시간 모드에서는 분 단위로 드물다).
- Host는 이를 불변 스냅샷(`HitRegionSnapshot { monitorId, epoch, originScreenPx, Region[] }`)으로 만들어 `Volatile.Write`로 교체한다. T-InputWorker는 락 없이 읽는다.
- 좌표계: 레이어 창 클라이언트 기준 물리 px. 판정 시 `local = cursorScreen − layerOriginScreen`.
- 영역 수 상한 64(초과분은 우선순위 낮은 것부터 잘라냄). 선형 탐색으로 충분(Est. < 1µs).
- UI가 재로드되면 `epoch`이 초기화되므로 Host는 새 `ui.ready` 이후 첫 sync까지 이전 스냅샷을 무효 처리한다(낡은 좌표로 판정하지 않음).

## 4.5 정밀 게이팅(Gating) 체인

비용이 낮은 검사부터 순서대로. 하나라도 실패하면 "바탕화면 상호작용 아님"으로 처리.

| 단계 | 검사 | 비용 | 실패 시 |
|---|---|---|---|
| **G0** 정책 | M-POLICY 상태가 상호작용 허용(전체화면·잠금·RDP 정책·사용자 일시정지 아님), `interaction.enabled`, (설정 시) 수정자 키 눌림 | 필드 읽기 | 무시 |
| **G1** 기하 조기 기각 | 커서가 어느 레이어 사각형 안인가 / 작업 표시줄 사각형·자동 숨김 피크 영역 밖인가 / **현재 `Idle`이고 버튼 이벤트가 아니면** 히트 영역 경계 상자(+8px) 안인가 | 사각형 비교 | 무시 — 전체 이동 이벤트의 대부분이 여기서 끝남(Est. 100ns) |
| **G2** 바탕화면 표면 | `WindowFromPoint(pt)`가 바탕화면 구성 창인가(아래 의사코드) | Est. 1~3µs | hover 해제 |
| **G3** 포그라운드(옵션) | `interaction.hoverRequiresDesktopForeground`가 켜져 있으면 `GetForegroundWindow()`의 루트가 바탕화면인가 | Est. < 1µs | hover 해제 |
| **G4** 아이콘 가드 | 커서가 아이콘 점유 사각형 위가 아닌가(§4.6) | 해시 조회 | hover 해제(아이콘 우선) |
| **G5** 버튼 상태 | 버튼이 눌린 채 이동 중이 아닌가(드래그/러버밴드/타 앱 드래그 앤 드롭) | 필드 읽기 | hover 억제 |

```text
function IsDesktopSurfaceAt(pt) -> bool
    h ← WindowFromPoint(pt)                              // 물리 좌표(PMv2). 타 스레드에 메시지를 보내지 않음
    if h == 0: return false

    // 빠른 경로: 캐시된 핸들 비교
    if h ∈ { cache.listView, cache.defView, cache.iconsHost, cache.progman,
             cache.wallpaperWorker } ∪ cache.layerWindows:
        return true

    // 느린 경로: Explorer가 창을 재생성했을 수 있음 → 구조 검증 후 캐시 갱신
    root ← GetAncestor(h, GA_ROOT)
    if root ∉ { cache.progman, cache.iconsHost }: return false       // 메뉴(#32768), 플라이아웃, 타 앱 등
    if pid(h) != cache.explorerPid: return false
    if GetClassName(h) ∈ { "SysListView32", "SHELLDLL_DefView", "WorkerW", "Progman" }:
        cache.Refresh(); return true
    return false                                                      // 예: 이름 바꾸기 Edit 컨트롤
```

- **작업 표시줄 제외**: `Shell_TrayWnd`·`Shell_SecondaryTrayWnd`는 별도 top-level 창이라 G2에서 자연히 걸러지지만, **자동 숨김 피크 영역**(숨겨진 작업 표시줄이 올라올 가장자리 띠)은 바탕화면으로 판정되므로 G1에서 사각형으로 제외한다. 사각형은 `ABM_GETTASKBARPOS` + `EnumWindows("Shell_SecondaryTrayWnd")`로 캐시, 앱바 알림·`SPI_SETWORKAREA`에서 갱신.
- **컨텍스트 메뉴·시작 메뉴·알림 센터·위젯**: 모두 다른 루트 창이므로 G2에서 기각. 메뉴가 떠 있는 동안에는 그 **바깥** 바탕화면에서도 호버를 억제한다(포그라운드/활성 팝업이 `#32768`이면 G0에서 차단) — 메뉴 조작 중 툴팁이 튀어나오는 것을 방지.
- **포그라운드 요구(G3)를 기본으로 끄는 이유**: Windows는 비활성 창에도 호버 추적을 허용하며, 체류 지연(§4.7)이 스쳐 지나가는 커서를 걸러 준다. 방해된다는 사용자를 위해 설정으로 켤 수 있게만 한다.

## 4.6 아이콘 가드 — 전략 비교와 결정

`WindowFromPoint`는 아이콘 위든 빈 영역이든 같은 `SysListView32`를 돌려주므로 별도 판별이 필요하다.

| 전략 | 방식 | 정확도 | 입력 경로 비용 | 권한·오탐 리스크 | 판정 |
|---|---|---|---|---|---|
| (a) `LVM_HITTEST` 교차 프로세스 | `OpenProcess(VM_OPERATION\|VM_READ\|VM_WRITE)` → `VirtualAllocEx` → `WriteProcessMemory(LVHITTESTINFO)` → `SendMessageTimeout(LVM_HITTEST)` → `ReadProcessMemory` | 최고(라벨 포함 실제 히트) | 50~150µs + Explorer UI 스레드 의존 | **Explorer에 대한 메모리 쓰기 = 인젝션 유사 패턴**. AV/EDR 휴리스틱, 일부 안티치트가 주시. INV-2와 충돌 | 구현하되 **기본 비활성**(옵트인) |
| (b) UI Automation / MSAA 점 조회 | `IUIAutomation::ElementFromPoint` 또는 `AccessibleObjectFromPoint` → ControlType/Role이 ListItem인지 | 높음 | 1~10ms(교차 프로세스 COM) — 이동마다 호출 불가 | 접근성 API는 정식 경로. 단 OS 프록시가 내부적으로 교차 프로세스 접근을 할 수 있음 `[V-09]` | **보정·검증용 보조**(기동 시 보정, 선택적 클릭 시 확인) |
| (c) **`IFolderView` 점유 맵** | 셸 자동화 COM으로 전체 아이콘 위치·격자 간격을 읽어 점유 사각형 캐시 | 높음(셀 단위, 약간 보수적) | **O(1) 해시 조회, COM 호출 없음** | 문서화된 COM, 메모리 쓰기 없음 | **1순위(기본)** |
| (d) 수정자 키/안전 반경 | 예: `Alt`를 누른 동안만 상호작용, 또는 사용자 지정 제외 영역 | 사용자 의존 | 0 | 리스크 0 | 최종 폴백 + 사용자 옵션 |

### 4.6.1 점유 맵 구축 (T-Shell, STA)

```text
function BuildIconOccupancyMap() -> IconMap
    sw   ← CoCreateInstance(CLSID_ShellWindows) as IShellWindows
    disp ← sw.FindWindowSW(CSIDL_DESKTOP, empty, SWC_DESKTOP, out hwnd, SWFO_NEEDDISPATCH)
    sb   ← (disp as IServiceProvider).QueryService(SID_STopLevelBrowser, IID_IShellBrowser)
    fv   ← sb.QueryActiveShellView() as IFolderView2

    flags   ← fv.GetCurrentFolderFlags()                 // FWF_AUTOARRANGE, FWF_SNAPTOGRID, FWF_NOICONS
    if flags & FWF_NOICONS: return IconMap.Empty          // "바탕 화면 아이콘 표시" 꺼짐
    (mode, iconSize) ← fv.GetViewModeAndIconSize()
    spacing ← fv.GetSpacing()                             // 격자 셀 크기(리스트뷰 클라이언트 px)
    origin  ← ClientToScreen(listView, (0,0))             // 가상 화면 좌표로 변환

    rects ← []
    for pidl in fv.Items(SVGIO_ALLVIEW):
        p ← fv.GetItemPosition(pidl)                      // 아이콘 위치(클라이언트 좌표)
        cell ← Rect( p.x + calib.dx, p.y + calib.dy, calib.w ?? spacing.x, calib.h ?? spacing.y )
        rects.add( Inflate(cell + origin, guardMargin = 4px × scale) )
    return IconMap(rects, gridHash(cellSize = spacing), bands = DetectIconBands(rects))
```

- **보정(`calib`)** `[V-08]`: `GetItemPosition`이 돌려주는 점과 실제 "아이콘+라벨" 경계의 오프셋은 뷰 모드·아이콘 크기에 따라 다르다. 상수로 적어 두지 않고 매번 재서 맞춘다.
  - 시점: 첫 구축, 그리고 아이콘 크기·보기 모드·격자 간격·DPI가 바뀐 뒤의 첫 구축.
  - 방법: 같은 순간의 `IFolderView` 위치(점)와 UIA `BoundingRectangle`(경계)을 짝지어 `dx`, `dy`는 차이의 중앙값, `w`, `h`는 경계의 최댓값으로 구한다. 짝은 가장 가까운 것끼리 맺고 격자 간격의 절반보다 멀면 버린다.
  - 실측 예(25H2, 48px 아이콘, 격자 76×100px, 100%): `dx = -14px`, `dy = +3px`, 보정 후 최대 오차 0.0px(기준 6px). 이 값은 예시이며 코드에 넣지 않는다.
  - 검증: 보정 후 최대 오차가 6px을 넘으면 그 보정을 버린다. UIA를 쓸 수 없거나 보정을 버리면 기본값 = 셀 전체를 왼쪽으로 `(격자 폭 − 아이콘 크기) / 2`만큼 옮긴 사각형 + 8px(보수적). 위 실측 예에서는 이 식도 −14px이 된다.
  - **UIA 핸들 규칙**: 아이콘 목록 요소는 `CacheRequest`(`AutomationElementMode.None`)를 켜기 **전에** `AutomationElement.FromHandle`로 얻는다. 켠 뒤에 얻으면 UI 핸들이 없는 요소가 돌아와 `FindAll`이 `ArgumentNullException(pHandle)`로 실패한다. 경계가 비었거나 핸들이 없는 항목은 건너뛰고 셀 사각형으로 회피한다.
- **조회**: 격자 해시(셀 크기 = spacing)로 커서가 속한 셀과 이웃 8셀의 사각형만 검사. 자유 배치(격자 맞춤 끔)도 같은 구조로 처리.
- **실패 처리**: COM 호출 실패·타임아웃(예산 500ms)이면 이전 맵 유지, 3회 연속 실패 시 전략 (d)로 강등하고 트레이 알림.

### 4.6.2 무효화(갱신) 트리거

| 트리거 | 방법 | 디바운스 |
|---|---|---|
| 바탕화면 폴더 변화(생성/삭제/이름 변경) | `SHChangeNotifyRegister`(사용자·공용 바탕화면 PIDL, `SHCNE_CREATE\|DELETE\|RENAMEITEM\|MKDIR\|RMDIR\|UPDATEDIR`) | 300ms |
| 아이콘 이동 가능성 | `DragPassThrough` 종료(버튼 업) | 300ms |
| 아이콘 크기·보기 변경 | 바탕화면이 포그라운드일 때 Ctrl+휠 관측(휠 이벤트는 "신호"로만 사용) / `WM_SETTINGCHANGE` | 500ms |
| 해상도·DPI·작업 영역 변경 | M-LAYER 이벤트 | 500ms |
| 정렬/자동 정렬 메뉴 조작 | 바탕화면 컨텍스트 메뉴가 닫힌 직후(포그라운드 변화 관측) | 500ms |
| 안전망 | 바탕화면 가시 + 상호작용 가능 상태에서 60초 주기 재검증 | — |

갱신은 T-Shell에서 수행하고 결과만 불변 스냅샷으로 교체한다. 아이콘 100개 기준 Est. 10~100ms, 입력 경로와 무관.

### 4.6.3 낡은 캐시의 영향 분석

| 상황 | 결과 | 심각도 |
|---|---|---|
| 새 아이콘이 생겼는데 맵에 아직 없음 → 사용자가 그 아이콘을 클릭 | 아이콘 선택(정상) + 그 밑에 천체가 있으면 패널도 열림 | 낮음(성가심). 300ms 내 자가 교정 |
| 아이콘이 지워졌는데 맵에 남음 → 그 자리의 천체를 클릭 | 패널이 안 열림 | 낮음. 300ms 내 자가 교정 |
| 맵 구축 불가 | 전략 (d)로 강등 | 중간. 기능 축소, 바탕화면은 무손상 |

어느 경우에도 바탕화면 기능 손상은 없다(INV-1).

## 4.7 포인터 상태 머신

### 4.7.1 상태

| 상태 | 의미 | 보유 데이터 |
|---|---|---|
| `Suspended` | 정책상 입력 감지 꺼짐 | — |
| `Idle` | 대상 없음 | — |
| `HoverPending(b)` | 천체 `b` 히트 영역 진입, 체류 확인 중 | 진입 시각, 타이머 |
| `Hovering(b)` | 툴팁 표시 중 | — |
| `PressArmed(b)` | `b` 위에서 좌버튼 눌림, 클릭 후보 | 누른 좌표 `p0`, 시각 `t0` |
| `DragPassThrough` | 드래그·러버밴드·타 버튼·타 앱 드래그 진행 중. 우리는 완전히 물러남 | 시작이 빈 바탕화면이었는지, 이동 여부 |
| `PanelOpen(s)` | **병렬 영역**: 패널이 천체 `s`를 표시 중(고정 여부 포함). 위 상태들과 동시에 성립하며, 패널이 열려 있어도 다른 천체 호버는 계속 동작 |

기본 흐름은 `Idle → HoverPending → Hovering → (클릭) PanelOpen`, 버튼이 눌린 채 움직이면 언제든 `DragPassThrough`.

### 4.7.2 타이밍·임계값 상수

| 상수 | 기본값 | 범위(설정) | 설명 |
|---|---|---|---|
| `T_dwell` | 90ms | 0~500 | 진입 후 툴팁 표시까지 체류 시간. 하이라이트 링은 0ms(즉시) |
| `T_leaveGrace` | 60ms | 고정 | 영역 이탈 후 실제 해제까지 유예(깜박임 방지) |
| `R_exitMargin` | 4px × scale | 고정 | 이탈 판정은 `r_hit + 4px`(히스테리시스) |
| `D_drag` | `max(4px, SM_CXDRAG) × scale` | 시스템 | 드래그 임계 이동량 |
| `T_clickMax` | 1000ms | 고정 | 누름 지속이 이를 넘으면 클릭으로 보지 않음 |
| `T_rehover` | 100ms | 고정 | 드래그 종료 후 호버 재평가 지연 |

### 4.7.3 전이표

| # | 현재 상태 | 이벤트 | 가드 | 다음 상태 | 동작 |
|---|---|---|---|---|---|
| 1 | Idle | Move | 게이트 통과 ∧ hit = b | HoverPending(b) | `hoverPreview(b)`(링 즉시 표시), `T_dwell` 타이머 |
| 2 | HoverPending(b) | Move | hit = b | 유지 | — |
| 3 | HoverPending(b) | Move | hit = c ≠ b | HoverPending(c) | 타이머 재시작, `hoverPreview(c)` |
| 4 | HoverPending(b) | Move | hit = ∅ 또는 게이트 실패 | Idle | 타이머 취소, `hoverLeave` |
| 5 | HoverPending(b) | 타이머 만료 | 여전히 hit = b | Hovering(b) | `hoverEnter(b, tooltipAnchor, placement)` |
| 6 | Hovering(b) | Move | 거리 ≤ r_hit + `R_exitMargin` ∧ 게이트 통과 | 유지 | — |
| 7 | Hovering(b) | Move | 이탈이 `T_leaveGrace` 이상 지속 또는 게이트 실패 | Idle (또는 규칙 1로 새 대상) | `hoverLeave` |
| 8 | HoverPending/Hovering(b) | LDown | 게이트 통과 ∧ hit = b | PressArmed(b, p0, t0) | 툴팁 숨김(링 유지) |
| 9 | Idle | LDown | 게이트 통과 ∧ hit = b (호버 없이 바로 클릭) | PressArmed(b, p0, t0) | `hoverPreview(b)` |
| 10 | PressArmed(b) | Move | `|p − p0| > D_drag` | DragPassThrough | 클릭 취소, `hoverLeave` — **러버밴드로 판정** |
| 11 | PressArmed(b) | LUp | `|p − p0| ≤ D_drag` ∧ `t − t0 ≤ T_clickMax` ∧ 게이트 통과 | Hovering(b) + PanelOpen | 후보 1개면 `click(b)`, 여러 개면 클러스터 선택(§4.8) |
| 12 | PressArmed(b) | LUp | 위 가드 불충족 | Idle | — |
| 13 | Idle/Hover* | LDown | 바탕화면 ∧ 아이콘 위 | DragPassThrough | `hoverLeave` — 아이콘 클릭/더블클릭/드래그는 전부 바탕화면 몫 |
| 14 | Idle | LDown | 바탕화면 ∧ 빈 영역 ∧ hit = ∅ | DragPassThrough(emptyStart) | — |
| 15 | 모든 상태 | LDown | 바탕화면 아님 | DragPassThrough(foreign) | `hoverLeave` — 타 앱에서 시작한 드래그 앤 드롭 포함 |
| 16 | 모든 상태 | RDown / MDown / X버튼 | — | DragPassThrough | `hoverLeave` — 우클릭 메뉴는 절대 처리하지 않음 |
| 17 | DragPassThrough | 모든 버튼 Up | — | Idle (`T_rehover` 후 호버 재평가) | emptyStart ∧ 이동 없음 ∧ 패널 비고정 → `Panel.Close`; 아이콘 맵 갱신 예약 |
| 18 | 모든 상태 | Wheel | — | 유지 | 무시(바탕화면 포그라운드 + Ctrl이면 아이콘 크기 변경 신호로만 사용) |
| 19 | 모든 상태 | PolicySuspend | — | Suspended | 전부 숨김, 입력 등록 해제 |
| 20 | Suspended | PolicyResume | — | Idle | 재등록, 150ms 후 현재 커서로 호버 재평가 |

### 4.7.4 Click vs Icon Double-Click vs Rubberband 구분 정리

| 사용자 동작 | 구분 근거 | 우리 반응 | 바탕화면 반응 |
|---|---|---|---|
| 천체 클릭(빈 영역) | 규칙 11: 누름·뗌이 `D_drag` 이내, 아이콘 점유 아님 | 패널 열기 | 아이콘 선택 해제(무해) |
| 천체 더블클릭 | 규칙 11이 두 번. 두 번째는 이미 같은 천체 → 무동작 | 패널 유지(토글하지 않음) | 없음(빈 영역 더블클릭은 기본 동작 없음) |
| 아이콘 클릭/더블클릭 | 규칙 13: 아이콘 가드에서 누름 시점에 이탈 | 없음 | 선택/실행 |
| 아이콘 드래그 | 규칙 13 → 17 | 없음(드래그 중 호버 억제) | 이동/드롭 |
| 러버밴드(빈 영역에서 시작) | 규칙 14 → 17 | 없음 | 범위 선택 |
| 러버밴드(천체 위에서 시작) | 규칙 10: 이동량이 `D_drag` 초과 | 클릭 취소 | 범위 선택 |
| 빈 영역 단순 클릭 | 규칙 14 → 17(이동 없음) | 비고정 패널 닫기 | 선택 해제 |
| 우클릭(어디든) | 규칙 16 | 없음 | 컨텍스트 메뉴 |
| 타 앱 → 바탕화면 드롭 | 규칙 15 | 없음 | 드롭 처리 |

클릭은 **버튼을 뗄 때 즉시** 확정한다. 더블클릭 대기 시간(`GetDoubleClickTime`)만큼 지연시키지 않는다 — 아이콘 더블클릭은 가드에서 이미 분리되고, 빈 영역 더블클릭에는 지켜야 할 기본 동작이 없기 때문이다.

### 4.7.5 확대와 이동(1.0.6)

바탕화면은 왼쪽 끌기(범위 선택, 아이콘 이동)와 Ctrl+휠(아이콘 크기)을 쓴다. 입력을 가로채지 않으면서 시점을 바꾸는 방법을 둘로 나눴다.

| | 고정한 채로(`interaction.desktopZoom`, 기본 켬) | 시점 조절 모드(`interaction.viewAdjust`) |
|---|---|---|
| 확대 | Shift+휠 | 휠, 막대의 슬라이더 |
| 이동 | 가운데 단추로 끌기 | 왼쪽 단추로 끌기 |
| 반응하지 않는 곳 | Ctrl·Alt를 누른 동안, 아이콘·작업 표시줄·다른 창 위 | 없음. 아이콘을 덮으므로 그동안 아이콘을 누를 수 없다 |
| 입력 | Raw Input으로 보기만 함 | 바탕화면 바로 위의 투명한 창이 직접 받음. 전역 입력은 해제 |
| 시작과 끝 | — | 트레이, 설정 창, `Ctrl+Alt+Z`(`interaction.adjustHotkey`). Esc, "완료", 다른 창이나 작업 표시줄 누르기로 끝남 |

상태 머신에는 가운데 단추로 끄는 `Panning`을 더했다. 휠은 상태를 바꾸지 않고 가리키기만 거둔다. 빈 바탕화면의 Shift+휠과 가운데 단추는 Explorer가 쓰지 않으므로 기본으로 켠다. 시점은 `view.camera`에 저장한다. 비정상 종료 뒤와 자동 시작에서는 시점 조절 모드를 이어서 켜지 않는다. 원인 진단은 [PHASE5_RESULTS.md](PHASE5_RESULTS.md)에 있다.

## 4.8 겹침 처리 — 클러스터 선택(Disambiguation)

```text
candidates ← { region | dist(cursor, region.center) ≤ region.r }
if |candidates| == 0: hit ← ∅
else:
    sort by score = dist / r  (작을수록 우선), 동률은 z 우선순위(선택된 천체 > 행성 > 왜소행성 > 후보 > 위성 > 탐사선)
    hit ← candidates[0]                                   // Hover는 항상 최근접 1개

ambiguous ← |candidates| ≥ 2 and (
              dist(c0.center, c1.center) < 12px × scale    // 스프라이트가 실제로 겹침
           or |score(c0) − score(c1)| < 0.15 )              // 커서가 둘 사이 정중앙 부근
on click:
    if ambiguous: PanelController.OpenPicker(candidates[0..5], anchor = cursor)
    else:         PanelController.Open(hit)
```

- 선택 팝오버는 패널 창을 **피커 모드**(작은 목록: 색 점 + 국문/영문 이름 + 분류 + 태양 거리)로 띄운다. 항목 클릭 → 그 천체 패널로 전환, ESC/바깥 클릭 → 닫기.
- Hover 중 겹침이면 툴팁 하단에 "+N개 겹침 · 클릭하여 선택" 배지를 붙인다.
- 위성은 부모가 선택되었거나 `layers.moons = always`일 때만 히트 영역을 발행한다.

## 4.9 상세 패널 창 전략

### 4.9.1 비교

| 기준 | (P1) 레이어 내부 DOM 오버레이 | (P2) 독립 top-level 팝업 창 |
|---|---|---|
| 아이콘과의 관계 | 아이콘이 패널 **위에** 그려짐(가독성 파괴) | 패널이 최상단 |
| 포커스·키보드(ESC, Tab, Ctrl+C) | 불가(레이어는 포커스를 받지 않음). 전역 키 감시 필요 → 금지 | 창 활성화 후 정상 동작 |
| 스크롤 | 휠을 관측해 합성해야 함(INV-1 위반 소지, 바탕화면도 같이 반응) | 정상(비활성 창 위 휠 스크롤도 Windows 기본 지원) |
| 텍스트 선택·복사·링크 클릭 | 불가/합성 필요 | 정상 |
| 접근성(스크린 리더) | 불가 | 정상 |
| 다중 모니터 배치 | 레이어 범위 내로 제한 | 자유 |
| 추가 비용 | 없음 | 렌더러 프로세스 1(Est. +50~80MB, 열려 있을 때만) |
| 판정 | 기각 | **채택** |

### 4.9.2 패널 창 사양

| 항목 | 값 |
|---|---|
| 소유 스레드 | T-UI (Explorer 입력 큐와 분리) |
| 스타일 | `WS_POPUP`, `WS_EX_TOOLWINDOW`(작업 표시줄·Alt+Tab 제외), 소유자 = 숨김 top-level 창 |
| 외형 | `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`, `DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW`(아크릴), `DWMWA_USE_IMMERSIVE_DARK_MODE`. 백드롭 미지원 환경은 불투명 다크 카드 |
| Z-order | 비고정: 일반(열 때 `HWND_TOP`). 고정: `WS_EX_TOPMOST` |
| 표시 | `ShowWindow(SW_SHOWNOACTIVATE)` + `SetWindowPos(HWND_TOP, SWP_NOACTIVATE)` → 이후 최선 노력 `SetForegroundWindow` `[V-10]` |
| 포커스 정책 | `panel.focusOnOpen = bestEffort`(기본). 활성화 실패해도 패널은 정상 표시·사용 가능: 휠 스크롤 즉시 동작, 패널 안 첫 클릭으로 활성화되어 ESC 동작. `AttachThreadInput` 강제 활성화는 사용하지 않음 |
| WebView | 지연 생성 + 사전 워밍(기동 10초 후 유휴 시 숨김 상태로 생성 → `TrySuspendAsync`). 닫은 뒤 5분 유휴면 다시 일시 중단 |
| 크기 | 논리 380×(콘텐츠 높이, 최대 `min(720, 작업영역 높이 − 48)`), 폭 340~460. UI가 `ui.panel.resize`로 희망 높이를 보고 |
| DPI | PMv2. `WM_DPICHANGED`의 제안 사각형 적용 |

### 4.9.3 배치 알고리즘

```text
function PlacePanel(anchorRect /*천체 화면 사각형*/, monitor, mode) -> Rect
    work ← monitor.workArea deflated by 12px × scale
    if mode == drawer:
        side ← (sceneCenter.x > work.center.x) ? left : right      // 태양·내행성을 가리지 않는 쪽
        return Rect(side edge, work.top, width = 400 × scale, height = work.height)
    // card
    prefer ← (anchor.center.x ≥ sceneCenter.x) ? [right, left, below, above]
                                               : [left, right, below, above]   // 태양 반대 방향 우선
    for side in prefer:
        r ← Rect adjacent to anchorRect on `side`, gap 16px × scale, size = panelSize
        r ← ClampInto(r, work)                    // 세로는 밀어 넣기 허용
        if not Intersects(r, Inflate(anchorRect, 8px)) : return r
    return CenterIn(work, panelSize)              // 최후: 중앙
```

패널은 **클릭이 발생한 모니터**에 뜬다. 모니터 구성이 바뀌어 그 모니터가 사라지면 주 모니터 중앙으로 이동.

### 4.9.4 닫기(Light Dismiss) 규칙

| 트리거 | 비고정 패널 | 고정 패널 |
|---|---|---|
| ESC(패널 포커스 시), 닫기 버튼 | 닫힘 | 닫힘 |
| 빈 바탕화면 클릭(규칙 17) | 닫힘 | 유지 |
| 다른 천체 클릭 | 내용 전환 | 내용 전환 |
| 포그라운드가 패널·바탕화면·설정 창이 아닌 창으로 변경 | 닫힘 | 유지 |
| 전체화면/잠금/디스플레이 꺼짐 등 정책 중단 | 닫힘 | 숨김 → 복귀 시 재표시 |
| 가상 데스크톱 전환 | 닫힘 | 현재 데스크톱에 재표시 |
| 모니터 구성 변경 | 닫힘 | 재배치 |

외부 링크는 패널이 직접 열지 않는다: `ui.command{openExternal}` → Host가 허용 목록 검증 후 기본 브라우저로 실행(§8.5.4).

## 4.10 안티치트·전체화면 정책

### 4.10.1 위험 검토

| 항목 | 우리 동작 | 위험 평가 |
|---|---|---|
| 게임 프로세스 접근 | 없음. 어떤 타 프로세스에도 `PROCESS_VM_*` 핸들을 열지 않음(기본 구성). Explorer에는 `SYNCHRONIZE`만 | 낮음 |
| 입력 합성(`SendInput`) | 없음 | — |
| DLL 인젝션/전역 훅 DLL | 없음(`WH_MOUSE_LL`은 인젝션 없는 훅이며 그마저 폴백) | 낮음 |
| 게임 위 오버레이 | 없음. 전체화면 감지 시 패널·툴팁 전부 닫음 | 낮음 |
| 화면 캡처 | 픽셀 검증용 `BitBlt`는 바인딩 직후 1회, 전체화면 상태에서는 실행 안 함 | 낮음 |
| Raw Input 등록 | 전체화면 상태에서 해제 | 매우 낮음 |
| `WH_MOUSE_LL`(폴백 사용 시) | 전체화면 상태에서 언훅. 커널 안티치트(부팅 시 상주형)가 설치된 PC에서는 훅 존재 자체를 주시할 수 있음 | 낮음~중간. **보증 불가** |
| `LVM_HITTEST` 옵트인 | Explorer 메모리 쓰기 발생 | 중간 → 기본 꺼짐, 설정 UI에 경고 문구 |

### 4.10.2 전체화면 감지 → 입력 감지 해제

```text
신호(이벤트 구동):
  S1  ABN_FULLSCREENAPP (숨김 창을 ABM_NEW로 앱바 등록. 화면 공간은 예약하지 않음)        [V-13]
  S2  SHQueryUserNotificationState ∈ { QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_BUSY, QUNS_PRESENTATION_MODE }
  S3  포그라운드 창 사각형 ⊇ 해당 모니터 사각형  ∧  루트가 바탕화면·셸이 아님  ∧  cloaked 아님   (테두리 없는 전체화면)
평가 시점: EVENT_SYSTEM_FOREGROUND, S1 수신, MOVESIZEEND, 그리고 전체화면 상태에서는 2초 주기 재확인

진입:  (S1 or S2 or S3) 참  →  즉시
        InputRouter.Suspend()      // RIDEV_REMOVE 또는 UnhookWindowsHookEx  — 목표 ≤ 250ms
        Panel.CloseAll(); 렌더 정지 — 목표 ≤ 1s
        10초 지속 → UI에 releaseGpu(WebGL 컨텍스트 해제) + 컨트롤러 숨김/일시 중단
        5분 지속(`policy.deepSleepMinutes`) → 딥슬립: 모든 WebView 컨트롤러 폐기(브라우저 프로세스 종료),
                                             레이어 창에는 마지막 프레임 스냅샷 비트맵을 GDI로 표시
이탈:  세 신호 모두 거짓이 3초 지속(히스테리시스)  →  복귀: 컨트롤러/컨텍스트 재생성 → 입력 재등록
```

- 프로세스 이름 기반 게임 목록은 사용하지 않는다(프로세스 열거·핸들 열기 자체를 피함). 대신 트레이에 **"게임 모드: 상호작용 끄기"** 수동 토글을 둔다.
- 창 모드 게임(전체화면이 아님)은 감지되지 않는다. 이 경우에도 입력 백엔드가 Raw Input이면 게임과 같은 API를 쓰는 평범한 프로세스일 뿐이다.

## 4.11 입력 서브시스템 장애 모드

| 장애 | 감지 | 조치 |
|---|---|---|
| Raw Input 미수신 | 자가 진단(3초) | LL 훅 폴백, 로그 `input.backend.fallback` |
| LL 훅 묵시 해제 | 1Hz 생존 확인 | 재설치(1분 3회 한도) → 초과 시 입력 비활성 + 알림 |
| 링 버퍼 포화 | 드롭 카운터 | Move 드롭은 무해. Button 드롭 발생 시 FSM을 `Idle`로 리셋 |
| 버튼 Up 유실(잠금 화면·UAC 진입 등) | `DragPassThrough`가 3초 이상 지속되면 `GetAsyncKeyState`로 실제 버튼 상태 확인 | 눌려 있지 않으면 `Idle`로 복구 |
| 히트 영역 낡음(UI 재로드 중) | epoch 불일치 | 새 sync까지 히트 판정 중지 |
| 아이콘 맵 구축 실패 | COM 오류·타임아웃 | 이전 맵 유지 → 3회 실패 시 전략 (d) |
| T-InputWorker 예외 | 최상위 try/catch | FSM 리셋, 로그, 스레드 유지 |

---

# 5. 실시간 천체력(Ephemeris) 엔진 & 데이터 파이프라인

## 5.1 전체 구조

```
                 ┌───────────────────────── 빌드 타임 (tools/CatalogBuilder) ─────────────────────────┐
                 │ Horizons VECTORS(1900~2100) ─► seed.db (세그먼트 BLOB)                              │
                 │ Horizons ELEMENTS(에포크 사다리) ─► seed.db.orbital_elements                        │
                 │ JPL SBDB / 문헌 ─► catalog/*.json (물리 제원·메타데이터)                            │
                 └────────────────────────────────────────────────────────────────────────────────────┘
 런타임
 ┌────────────┐   UTC    ┌──────────────┐  JD_TDB   ┌──────────────────────────────────────────────┐
 │ SystemClock├─────────►│ TimeScales   ├──────────►│ EphemerisService (IEphemerisProvider)         │
 │ +불연속 감지│          │ UTC→TT→TDB   │           │  SelectSource(body, range):                   │
 └────────────┘          └──────────────┘           │   ① cache.db  (Horizons 수신분)   → precise   │
                                                    │   ② seed.db   (동봉 1900~2100)    → precise   │
 ┌──────────────────┐  샘플 upsert                  │   ③ Kepler로 격자 샘플 생성        → approx    │
 │ RefreshScheduler ├──────────────► cache.db ─────►│  결과: SampleSegment{jdStart, step, n, data}  │
 │ TTL·창·우선순위   │                               └───────────────┬──────────────────────────────┘
 └───────┬──────────┘                                               │ host.ephem.segment (base64 Float64)
         │ 직렬 요청(동시 1, 간격 ≥1.5s)                              ▼
 ┌───────▼──────────┐                               ┌──────────────────────────────────────────────┐
 │ HorizonsClient   │  Polly: 타임아웃·재시도·       │ UI EphemerisStore: 3차 Hermite 보간 →         │
 │ 요청 빌더/파서    │  서킷 브레이커·레이트 리미터    │ 위치/속도 → 투영·텔레메트리(astro 모듈)        │
 └───────┬──────────┘                               └──────────────────────────────────────────────┘
         ▼ HTTPS
   ssd.jpl.nasa.gov/api/horizons.api
```

**기본 천체 세트(v1.0 코어 카탈로그)**: 태양 + 8행성 + IAU 왜소행성 5 + 후보 4 = 주 천체 18개, 위성 15개(§5.8).

## 5.2 1차 정밀 소스 — NASA/JPL Horizons API

### 5.2.1 요청 사양

엔드포인트: `GET https://ssd.jpl.nasa.gov/api/horizons.api` (문서 기준 API v1.3 `[V-11]`. 응답의 `signature.version`이 `1.x`면 수용, 메이저가 다르면 거부하고 폴백).

| 파라미터 | 값 | 설명 |
|---|---|---|
| `format` | `json` | 봉투만 JSON, 본문은 `result` 문자열 |
| `COMMAND` | 천체별(§5.2.2) | 소천체는 세미콜론 접미(`'90482;'`), MPC 번호 또는 `DES=` 지정 |
| `OBJ_DATA` | `'NO'` | 물리 데이터 블록 생략(응답 축소) |
| `MAKE_EPHEM` | `'YES'` | |
| `EPHEM_TYPE` | `'VECTORS'` | 상태 벡터 |
| `CENTER` | `'500@10'`(태양 중심) / `'500@0'`(SSB) / `'500@399'`(지구 중심, 달) | §5.2.3 |
| `REF_PLANE` | `'ECLIPTIC'` | J2000 황도면 |
| `REF_SYSTEM` | `'ICRF'` | |
| `OUT_UNITS` | `'AU-D'` | AU, AU/day |
| `VEC_TABLE` | `'2'` | 위치+속도(6성분) |
| `VEC_CORR` | `'NONE'` | 기하학적 상태(광행시 보정 없음) |
| `VEC_LABELS` | `'NO'` | |
| `CSV_FORMAT` | `'YES'` | 쉼표 구분 |
| `START_TIME` / `STOP_TIME` | `'JD 2461400.5'` 형식 | **TDB 격자 시각**으로 요청(벡터 표의 시간축은 TDB) `[V-11]` |
| `STEP_SIZE` | `'120 d'`, `'3 h'` 등 | 천체별 격자 간격 |

- 모든 값은 작은따옴표로 감싸고 URL 인코딩한다(`'`→`%27`, `;`→`%3B`, `@`→`%40`, 공백→`%20`). 요청 URL은 화이트리스트 파라미터 빌더로만 생성하며 사용자 카탈로그 문자열은 정규식 `^[0-9A-Za-z =;\-]{1,32}$` 검증 후에만 `COMMAND`에 들어간다.
- 요청당 최대 2,000행이 되도록 창을 분할한다.

예시(오르쿠스, 2026-12-26 TDB부터 10년, 120일 간격):

```
https://ssd.jpl.nasa.gov/api/horizons.api?format=json&COMMAND=%2790482%3B%27&OBJ_DATA=%27NO%27
  &MAKE_EPHEM=%27YES%27&EPHEM_TYPE=%27VECTORS%27&CENTER=%27500%4010%27&REF_PLANE=%27ECLIPTIC%27
  &REF_SYSTEM=%27ICRF%27&OUT_UNITS=%27AU-D%27&VEC_TABLE=%272%27&VEC_CORR=%27NONE%27&VEC_LABELS=%27NO%27
  &CSV_FORMAT=%27YES%27&START_TIME=%27JD%202461400.5%27&STOP_TIME=%27JD%202465000.5%27&STEP_SIZE=%27120%20d%27
```

### 5.2.2 천체 지정 표

| body_id | 국문 | `COMMAND` (기본) | 대체 `COMMAND` | `CENTER` | 격자 간격 |
|---|---|---|---|---|---|
| `sun` | 태양 | `10` | — | `500@0` | 30 d |
| `mercury` | 수성 | `199` | `1` | `500@10` | 0.5 d |
| `venus` | 금성 | `299` | `2` | `500@10` | 2 d |
| `earth` | 지구 | `399` | `3`(지구-달 질량중심) | `500@10` | 3 d |
| `moon` | 달 | `301` | — | `500@399` | 3 h |
| `mars` | 화성 | `499` | `4` | `500@10` | 5 d |
| `jupiter` | 목성 | `5` | `599` | `500@10` | 30 d |
| `saturn` | 토성 | `6` | `699` | `500@10` | 60 d |
| `uranus` | 천왕성 | `7` | `799` | `500@10` | 120 d |
| `neptune` | 해왕성 | `8` | `899` | `500@10` | 120 d |
| `ceres` | 세레스 | `1;` | `DES=A801 AA;` | `500@10` | 20 d |
| `pluto` | 명왕성 | `9` | `999`, `134340;` | `500@10` | 120 d |
| `haumea` | 하우메아 | `136108;` | `DES=2003 EL61;` | `500@10` | 120 d |
| `makemake` | 마케마케 | `136472;` | `DES=2005 FY9;` | `500@10` | 120 d |
| `eris` | 에리스 | `136199;` | `DES=2003 UB313;` | `500@10` | 120 d |
| `orcus` | 오르쿠스 | `90482;` | `DES=2004 DW;` | `500@10` | 120 d |
| `quaoar` | 콰오아 | `50000;` | `DES=2002 LM60;` | `500@10` | 120 d |
| `gonggong` | 공공 | `225088;` | `DES=2007 OR10;` | `500@10` | 120 d |
| `sedna` | 세드나 | `90377;` | `DES=2003 VB12;` | `500@10` | 120 d |
| (플러그인 예) | 보이저 1/2, 뉴호라이즌스 | `-31` / `-32` / `-98` | — | `500@10` | 1 d |

설계 결정:

- **거대 행성과 명왕성은 계 질량중심(`5`~`9`)을 기본으로 쓴다.** 위성 천체력 스팬 제약이 없고(장기 타임 머신), 위성에 의한 본체의 단주기 흔들림이 성긴 격자에 에일리어싱되지 않는다. 본체 중심과의 차이는 명왕성 기준 최대 약 2,100km(1.4×10⁻⁵ AU)로 시각화에 무의미. 대체 `COMMAND`(본체 중심)는 스팬 내에서만 사용 가능한 옵션.
- `134340;`이 주천체 레코드로 해석되는지 소천체 레코드를 주는지는 `[V-11]`에서 확인하고, 결과와 무관하게 기본값은 `9`.
- 소천체는 번호 지정이 기본, `DES=` 임시 지정은 번호 조회가 모호 매칭 목록을 반환할 때의 대체 수단.
- 격자 시각은 `JD_TDB = 2451545.0 + k × step`(k 정수)로 **J2000 정렬**한다. 캐시와 시드의 격자가 항상 일치.

### 5.2.3 `CENTER` 사용 전략

| CENTER | 용도 |
|---|---|
| `500@10` (태양 중심) | 렌더링·텔레메트리의 기본 좌표. 모든 행성·소천체 |
| `500@0` (태양계 질량중심) | ① `COMMAND='10'`으로 태양의 SSB 위치를 받아 **질량중심 기준 표시 옵션**과 **케플러(SSB 요소) → 태양 중심 변환 검증**에 사용 ② TNO의 SSB 기준 접촉 요소 생성(빌드 타임, §5.3.2) |
| `500@399` (지구 중심) | 달 |
| `500@<모행성>` | 위성 정밀 모드(옵션) |

TNO를 SSB 요소로 다루는 이유: 태양은 목성 주기로 SSB 주위를 약 0.005 AU 흔들리므로, **태양 중심** 접촉 요소는 먼 천체일수록 에포크마다 출렁인다. SSB 기준 요소는 훨씬 안정적이어서 2체 전파 오차가 작다.

### 5.2.4 응답 구조와 파싱

```json
{
  "signature": { "source": "NASA/JPL Horizons API", "version": "1.3" },
  "result": "*******************************************************************************\n ... 헤더 ...\n$$SOE\n2461400.500000000, A.D. 2026-Dec-26 00:00:00.0000, <X>, <Y>, <Z>, <VX>, <VY>, <VZ>,\n2461520.500000000, A.D. 2027-Apr-25 00:00:00.0000, <X>, <Y>, <Z>, <VX>, <VY>, <VZ>,\n$$EOE\n ... 꼬리말 ..."
}
```

(`<X>` 등은 형식 설명용 표기. 실제 수치 샘플은 Phase 0에서 캡처해 `tests/fixtures/horizons/`에 저장하며 손으로 입력하지 않는다.)

```text
function ParseVectors(json, expected: {center, units, plane, step, jdStart, jdEnd}) -> Result<Segment>
    doc ← JsonDocument.Parse(json, maxDepth = 8); size ≤ 4MB
    if doc has "error": return PermanentError(doc.error)
    ver ← doc.signature.version;  if major(ver) != 1: return PermanentError(UnsupportedApiVersion)
    text ← doc.result (string)

    s ← IndexOf(text, "$$SOE"); e ← IndexOf(text, "$$EOE")
    if s < 0 or e < s: return ClassifyTextError(text)      // "No matches found", "Matching small-bodies",
                                                            // "No ephemeris for target", "prior to/after" 등
    header ← text[0..s]
    require header matches /Output units\s*:\s*AU-D/            else ValidationError
    require header matches /Reference frame\s*:\s*Ecliptic of J2000/i   else ValidationError
    require header matches /Center body name\s*:.*\((10|0|399|\d+)\)/ == expected.center
    solutionId ← capture(header, /Soln\.date:\s*(\S+)/) ?? capture(header, /Target body name:\s*(.+?)\s{2,}/)

    rows ← []
    for line in lines(text[s+5 .. e]) where not blank:
        f ← line.Split(',')                                 // 끝의 빈 필드 허용
        require f.Length ≥ 8
        jd ← ParseDouble(f[0], Invariant); v[0..5] ← ParseDouble(f[2..7])
        require all finite; |pos| < 2000 AU; |vel| < 1 AU/day
        rows.add(jd, v)
    require rows.Count ≥ 2
    require rows strictly increasing by jd, 간격 == expected.step ± 1e-6 d
    require rows[0].jd ≈ expected.jdStart and rows[^1].jd ≈ expected.jdEnd (± 1e-6 d)
    return Ok(Segment(rows, solutionId, sha256(text[s..e])))
```

- 숫자 파싱은 `CultureInfo.InvariantCulture`, `NumberStyles.Float`(지수 표기).
- **`result` 텍스트는 어떤 경로로도 UI에 HTML로 전달되지 않는다.** UI로 가는 것은 검증된 수치 배열과 `solutionId`(길이 64자 제한, 제어문자 제거)뿐.
- 파서는 Phase 0에서 캡처한 실제 응답(정상 3종, 오류 4종)으로 골든 테스트한다(T-EPH-005).

### 5.2.5 오류 분류

| 분류 | 조건 | 처리 |
|---|---|---|
| Transient | 타임아웃, 연결 실패, HTTP 429/5xx, `result`에 서버 혼잡 문구 | 지수 백오프 재시도(§5.5.5) |
| Permanent(천체) | HTTP 400, "No matches found", 모호 매칭 목록, 스팬 초과 | 대체 `COMMAND` 1회 시도 → 실패 시 해당 천체 7일 차단(`fetch_state = blocked`), 로컬 소스 사용 |
| Validation | 단위·좌표계·격자·유한성 검증 실패, API 메이저 버전 불일치 | 수신분 폐기, 해당 천체 1일 차단, 경고 로그 |
| Global | TLS 인증서 오류, DNS 실패 지속, 프록시 인증 요구 | 서킷 브레이커 Open(6시간), 트레이 상태에 "오프라인/차단됨" 표시. **인증서 검증 우회 금지** |

## 5.3 2차 오프라인 폴백 — 평균/접촉 궤도요소 + 케플러 전파

### 5.3.1 8행성: JPL 근사 요소(J2000.0 + 세기당 변화율)

출처: JPL SSD "Approximate Positions of the Planets"(Standish), J2000 평균 황도·춘분점. 아래는 **표 1**이며 유효 구간은 1800~2050년이다. 값은 **공표값을 옮긴 것이며 `tools/CatalogBuilder`가 원문 표와 대조 검증하고 T-EPH-003 골든 테스트로 고정**한다. `L` = 평균 황경, `ϖ` = 근일점 황경, `Ω` = 승교점 황경. 둘째 줄은 율리우스 세기당 변화율.

| 천체 | a [AU] | e | I [°] | L [°] | ϖ [°] | Ω [°] |
|---|---|---|---|---|---|---|
| 수성 | 0.38709927 | 0.20563593 | 7.00497902 | 252.25032350 | 77.45779628 | 48.33076593 |
| | +0.00000037 | +0.00001906 | −0.00594749 | +149472.67411175 | +0.16047689 | −0.12534081 |
| 금성 | 0.72333566 | 0.00677672 | 3.39467605 | 181.97909950 | 131.60246718 | 76.67984255 |
| | +0.00000390 | −0.00004107 | −0.00078890 | +58517.81538729 | +0.00268329 | −0.27769418 |
| 지구-달 질량중심 | 1.00000261 | 0.01671123 | −0.00001531 | 100.46457166 | 102.93768193 | 0.0 |
| | +0.00000562 | −0.00004392 | −0.01294668 | +35999.37244981 | +0.32327364 | 0.0 |
| 화성 | 1.52371034 | 0.09339410 | 1.84969142 | −4.55343205 | −23.94362959 | 49.55953891 |
| | +0.00001847 | +0.00007882 | −0.00813131 | +19140.30268499 | +0.44441088 | −0.29257343 |
| 목성 | 5.20288700 | 0.04838624 | 1.30439695 | 34.39644051 | 14.72847983 | 100.47390909 |
| | −0.00011607 | −0.00013253 | −0.00183714 | +3034.74612775 | +0.21252668 | +0.20469106 |
| 토성 | 9.53667594 | 0.05386179 | 2.48599187 | 49.95424423 | 92.59887831 | 113.66242448 |
| | −0.00125060 | −0.00050991 | +0.00193609 | +1222.49362201 | −0.41897216 | −0.28867794 |
| 천왕성 | 19.18916464 | 0.04725744 | 0.77263783 | 313.23810451 | 170.95427630 | 74.01692503 |
| | −0.00196176 | −0.00004397 | −0.00242939 | +428.48202785 | +0.40805281 | +0.04240589 |
| 해왕성 | 30.06992276 | 0.00859048 | 1.77004347 | −55.12002969 | 44.96476227 | 131.78422574 |
| | +0.00026291 | +0.00005105 | +0.00035372 | +218.45945325 | −0.32241464 | −0.00508664 |

- 계산: `T = (JD_TT − 2451545.0) / 36525`, 각 요소 `= 값 + 변화율 × T`, `ω = ϖ − Ω`, `M = L − ϖ`(±180°로 정규화).
- 지구 = 지구-달 질량중심 − `r_달(지구 중심) / 82.30057`. 달 벡터가 없으면 저정밀 달 이론(§5.8)으로 계산.
- **요소의 중심**: 토성·천왕성·해왕성의 요소는 **태양계 질량중심(SSB) 기준**으로 읽고 `r_helio = r_요소 − r_sun,ssb`(§5.3.2의 근사식, 같은 표로 계산)로 태양 중심으로 옮긴다. 수성~화성과 **목성은 태양 중심**으로 읽는다. JPL 원문은 중심을 밝히지 않으므로 Horizons와 대조해 정했다(1810~2050년 35개 시각, 최대 오차):

| 천체 | 태양 중심으로 읽을 때 | SSB 기준으로 읽을 때 | 채택 |
|---|---|---|---|
| 목성 | 455″ / 569×10³ km | 329″ / **1,599×10³ km**(한계 1,200×10³ km 초과) | 태양 |
| 토성 | 713″ / 2,802×10³ km | 767″ / 1,557×10³ km | SSB |
| 천왕성 | 102″ / 1,342×10³ km | 46″(2050년만 114″) / 769×10³ km | SSB |
| 해왕성 | 59″ / 1,257×10³ km | 11″ / 291×10³ km | SSB |

- **구간별 요소표**: 표 1은 유효 구간인 1800~2050년에서만 쓰고 검증도 그 안에서만 한다. JPL은 구간 밖 사용을 "유효하지 않다"고 명시한다.
  - 2051~2100년(타임 머신)의 기본 소스는 **Horizons 격자**(캐시·시드)다. 시드가 1900~2100년을 덮는다.
  - 격자가 없을 때(시드 손상·누락)만 **표 2a**(기원전 3000년~서기 3000년)와 **표 2b 보정항**으로 계산한다: `M = L − ϖ + bT² + c·cos(fT) + s·sin(fT)`(목성~해왕성만, 각도는 도). 평균 운동에도 같은 항의 도함수를 더한다. 값은 `tools/CatalogBuilder/sources/standish_table2a.txt`, `standish_table2b.txt`에서 기계적으로 옮기고 `verify-standish`가 대조한다.
  - 정확도 등급은 `approx-longterm`으로 낮춰 표시한다. 요청 구간이 2051-01-01을 걸치면 구간 전체를 표 2로 계산해 중간에 끊김이 없게 한다.
  - 참고: 2060~2100년 6개 시각에서는 표 1을 외삽한 값이 6개 행성(지구·화성·목성~해왕성)에서 표 2보다 황경이 더 가까웠다. 그래도 JPL이 오차를 공표한 표 2를 쓴다. 이 구간에서 정밀도가 필요하면 시드로 해결한다.

### 5.3.2 왜소행성·TNO·소천체: 접촉 요소 "에포크 사다리"

단일 에포크 접촉 요소의 2체 전파는 에포크에서 멀어질수록 오차가 커진다. 이를 막기 위해 **여러 에포크의 요소 세트**를 동봉하고 가장 가까운 에포크의 세트로 전파한다.

| 분류 | 요소 중심 | 사다리 간격 | 범위 | 세트 수/천체 |
|---|---|---|---|---|
| 주소행성대(Ceres, 사용자 추가 소행성) | 태양 | 1년 | 1900~2100 | 201 |
| TNO·왜소행성(Pluto, Haumea, Makemake, Eris, Orcus, Quaoar, Gonggong) | **SSB** | 10년 | 1900~2100 | 21 |
| Sedna | SSB | 25년 | 1900~2100 | 9 |
| 사용자 플러그인(요소만 제공) | 제공된 대로 | 단일 | — | 1 |

- 생성: 빌드 타임에 Horizons `EPHEM_TYPE='ELEMENTS'`(`CENTER='500@10'` 또는 `'500@0'`, `REF_PLANE='ECLIPTIC'`, `OUT_UNITS='AU-D'`, `CSV_FORMAT='YES'`)를 사다리 에포크로 조회. 출력 열 `EC, QR, IN, OM, W, Tp, N, MA, TA, A, AD, PR` 중 `A, EC, IN, OM, W, MA, N, QR, Tp`를 저장.
- **평균 운동 `n`은 출력값 `N`을 그대로 저장·사용**한다(중심에 따라 다른 GM 가정과의 불일치 방지).
- SSB 요소로 계산한 위치는 `r_helio = r_ssb − r_sun,ssb`로 변환. `r_sun,ssb`는 캐시/시드의 태양 SSB 샘플을 쓰고, 그것도 없으면 거대 행성 케플러 위치로 근사: `r_sun,ssb ≈ −Σ (r_p / (m☉/m_p))`, 질량비 목성 1047.3486, 토성 3497.898, 천왕성 22902.98, 해왕성 19412.24.

### 5.3.3 전파 알고리즘

```text
function PropagateElliptic(el, jdTdb) -> (r, v)            // el: a, e, i, Ω, ω, M0, n(°/d), epoch
    M ← Wrap(el.M0 + el.n × (jdTdb − el.epoch), −180°, 180°) → rad
    E ← SolveKepler(M, el.e)
    cosE, sinE ← cos E, sin E
    // 궤도면 좌표
    xp ← a (cosE − e);            yp ← a √(1−e²) sinE
    k  ← n_rad · a / (1 − e cosE)
    vxp ← −k sinE;                vyp ← k √(1−e²) cosE
    // 회전: Rz(Ω) · Rx(i) · Rz(ω)
    return Rotate(xp, yp, 0; ω, i, Ω), Rotate(vxp, vyp, 0; ω, i, Ω)     // ECLIPJ2000, AU, AU/day

function SolveKepler(M, e) -> E                              // 타원, 0 ≤ e < 1
    E ← (e < 0.8) ? M + e·sin M : π·sign(M)                  // 시작값(고이심률은 π에서 시작해 발산 방지)
    repeat up to 12:
        f  ← E − e sin E − M
        f1 ← 1 − e cos E
        f2 ← e sin E
        dE ← −f / (f1 − 0.5·f·f2/f1)                         // Halley 보정을 넣은 Newton-Raphson
        E  ← E + dE
        if |dE| < 1e−13: return E
    return Bisect(E ↦ E − e sin E − M, −π, π, tol = 1e−13)   // 안전망(이론상 도달하지 않음)

function PropagateHyperbolic(el, jdTdb)                      // e > 1: 탐사선·성간 천체
    M ← n_rad × (jdTdb − el.tp);  solve  e·sinh H − H = M  (Newton, 시작값 H = asinh(M/e))
    r_p ← a(1 − e cosh H) 등 표준식 (a < 0)

분기: e < 0.999 → Elliptic,  e > 1.001 → Hyperbolic,  그 사이 → 보편 변수(Stumpff) 해법
```

수렴 요건(T-EPH-002): `e ∈ {0, 0.0086, 0.2056, 0.44, 0.85, 0.97}` × `M ∈ [−π, π]` 1만 점에서 잔차 `|E − e sin E − M| < 1e−12`, 반복 ≤ 8회.

### 5.3.4 정확도 한계 (명시)

| 소스 | 대상 | 각도 오차 | 거리 오차 | 근거 |
|---|---|---|---|---|
| JPL 근사 요소 표 1(1800~2050) | 수성·금성·지구·화성 | ≤ 15″ / 20″ / 20″ / 40″ | ≤ 1 / 4 / 6 / 25 ×10³ km | JPL 공표 |
| 〃 | 목성·토성 | ≤ 400″ / 600″ (0.11° / 0.17°) | ≤ 600 / 1,500 ×10³ km | JPL 공표(목성-토성 대부등 미반영) |
| 〃 | 천왕성·해왕성 | ≤ 50″ / 10″ | ≤ 1,000 / 200 ×10³ km | JPL 공표 |
| JPL 근사 요소 표 2a+2b(2051~2100에 사용) | 수성·금성·지구·화성 | ≤ 20″ / 40″ / 40″ / 100″ | ≤ 1 / 8 / 15 / 30 ×10³ km | JPL 공표(기원전 3000~서기 3000) |
| 〃 | 목성·토성·천왕성·해왕성 | ≤ 600″ / 1,000″ / 2,000″ / 400″ | ≤ 1,000 / 4,000 / 8,000 / 4,000 ×10³ km | JPL 공표(〃) |
| 에포크 사다리(1년) | Ceres | ≤ 0.05° (목표) | ≤ 0.002 AU (목표) | 설계 목표, T-EPH-004로 실측 |
| 에포크 사다리(SSB, 10년) | TNO·왜소행성 | ≤ 0.02° (목표) | ≤ 0.01 AU (목표) | 설계 목표, T-EPH-004로 실측 |
| 단일 에포크 요소 | 사용자 플러그인 | 에포크 ±5년 내 수 분각~0.1°, 그 밖은 보장 없음 | — | UI에 "근사" 배지 |

**화면 영향**: 8행성 표준 프리셋 1080p에서 토성 화면 반경 약 358px → 0.17°는 약 1.1px. 폴백 상태에서도 배치는 육안상 동일하다. 한계는 텔레메트리 숫자(특히 km 단위 거리)에 나타나므로, 폴백 소스일 때 패널은 유효 숫자를 줄이고 "근사(케플러)" 배지를 표시한다.

## 5.4 시간계 변환 명세

### 5.4.1 변환 사슬

```text
시스템 시각 (FILETIME, UTC)                    ← GetSystemTimePreciseAsFileTime / DateTimeOffset.UtcNow
   │  로컬 표시(KST 등)는 표시 계층에서만 사용. 내부 계산은 전부 UTC에서 출발
   ▼
JD_UTC  = unixSeconds / 86400 + 2440587.5
   ▼  ΔAT(UTC) = TAI − UTC  (윤초표 조회; 2017-01-01 이후 37 s)
TAI     = UTC + ΔAT
   ▼
TT      = TAI + 32.184 s                         → 현재 TT − UTC = 69.184 s
   ▼  g = 357.53° + 0.98560028° × (JD_TT − 2451545.0)
TDB     ≈ TT + 0.001657 s × sin g + 0.000014 s × sin 2g      (진폭 ≤ 1.7 ms)
   ▼
JD_TDB  = JD_UTC + (ΔAT + 32.184 s + (TDB − TT)) / 86400
```

검산 예: 2026-12-26 00:00:00 UTC → `unixSeconds = 1 798 243 200` → `JD_UTC = 2461400.5` → `JD_TT = 2461400.5 + 69.184/86400 = 2461400.500800741`.

### 5.4.2 윤초와 ΔT

| 구간 | 처리 |
|---|---|
| 1972-01-01 ~ 윤초표 마지막 항목 | `catalog/leap_seconds.json` 조회(IERS Bulletin C 기반, 카탈로그 버전으로 갱신) |
| 표 마지막 항목 이후(미래) | 마지막 ΔAT 고정. 향후 윤초 삽입/삭제는 카탈로그 업데이트로 반영 |
| 1972년 이전(타임 머신) | UTC가 정의되지 않으므로 `TT − UT` 근사 다항식(Espenak–Meeus) 사용 |
| 윤초 삽입 순간(23:59:60) | Windows·.NET은 기본적으로 60초를 표현하지 않는다. 1초간 최대 1초 오차를 허용(수성 기준 47km, 화면상 무의미) |

오차 한계: 시간 오차 1분 = 수성 공전 0.00005°. ΔT 모델 불확실성(미래 수십 초)은 시각화·표시 정밀도에 영향이 없다. TDB−TT 보정(≤1.7ms)은 Horizons 골든 테스트와의 정합을 위해 구현한다.

### 5.4.3 표시 시간대

- `display.timeZone = "auto"`(기본): `TimeZoneInfo.Local`을 IANA ID로 변환. 실패하면 `Asia/Seoul`(KST, UTC+9, 일광 절약 없음).
- HUD·패널에서 KST/UTC(또는 로컬/UTC) 원클릭 전환. 내부 값은 항상 UTC·TDB.
- UI의 날짜 표시는 `Intl.DateTimeFormat(locale, { timeZone })`. TDB→UTC 역변환에 필요한 ΔT 표는 `host.catalog.sync`로 전달(표 조회만, 로직 중복 최소화).

### 5.4.4 시스템 시계 변경·불연속 감지

| 신호 | 감지 | 처리 |
|---|---|---|
| `WM_TIMECHANGE` | 숨김 top-level 창 | 즉시 재동기화 |
| 단조 시계 대비 벽시계 편차 | 틱마다 `Δ(UtcNow) − Δ(Stopwatch)` 계산, 절댓값 > 2초 | 재동기화 |
| 절전 복귀 | `PBT_APMRESUME*` | 재동기화 |
| 시간대 변경 | `WM_SETTINGCHANGE`/`WM_TIMECHANGE` 후 `TimeZoneInfo.ClearCachedData()` | 표시만 갱신 |

재동기화: `host.time.sync { discontinuity: true }` 전송 → UI는 **보간 애니메이션 없이** 새 시각으로 스냅(큰 변화면 250ms 크로스페이드) → 캐시 커버리지 재평가(시계가 10년 뒤로 가면 시드/케플러로 자연 전환) → 스케줄러 타이머 재계산. 실시간 모드의 UI 시간은 `jd = jdTdb₀ + (performance.now() − t₀)/86 400 000 × rate`로 진행하고 60초마다 Host 기준으로 보정한다.

## 5.5 캐싱·보간·갱신 전략

### 5.5.1 3차 Hermite 보간

구간 `[t₀, t₁]`, `h = t₁ − t₀`(일), `s = (t − t₀)/h`:

```text
p(s) = (2s³ − 3s² + 1)·p₀ + (s³ − 2s² + s)·h·v₀ + (−2s³ + 3s²)·p₁ + (s³ − s²)·h·v₁
v(s) = [ (6s² − 6s)·p₀ + (3s² − 4s + 1)·h·v₀ + (−6s² + 6s)·p₁ + (3s² − 2s)·h·v₁ ] / h
```

- 위치와 속도를 모두 가진 샘플에 최적(선형 보간 대비 같은 간격에서 수 자릿수 정확). 오차 상한 `≈ (ωh)⁴/384 × r`(원궤도 근사, ω = 각속도).
- 스플라인 전역 풀이가 필요 없어 세그먼트를 임의로 잘라 보내도 결과가 같다.
- 구현은 C#(`HermiteInterpolator`, 진단·도구용)과 TS(`hermite.ts`, 렌더용) 두 곳이며 공유 픽스처 `tests/fixtures/shared/hermite_cases.json`으로 동치성 검증(INV-7).

### 5.5.2 격자 간격과 보간 오차 (T-EPH-006 실측)

| 천체 | 간격 h | 최대 위치 오차 | 최대 속도 오차 [AU/day] | 비고 |
|---|---|---|---|---|
| 달(지구 중심) | 3 h | < 0.01 km | 2×10⁻¹⁰ | |
| 수성 | **0.5 d** (이전 2 d) | 6×10⁻¹⁰ AU | 3×10⁻⁹ | |
| 금성 | **2 d** (이전 4 d) | 1.9×10⁻⁸ AU | 3×10⁻⁸ | |
| 지구 | **3 d** (이전 5 d) | 3.4×10⁻⁸ AU | 3.3×10⁻⁸ | 달에 의한 월주기 흔들림 포함 |
| 화성 | **5 d** (이전 10 d) | 1.7×10⁻⁸ AU | 1×10⁻⁸ | |
| Ceres | 20 d | 4.1×10⁻⁷ AU | 5.9×10⁻⁸ | |
| 목성·토성 | 30 d·60 d | 4.6×10⁻⁸ / 1.1×10⁻⁷ AU | 5×10⁻⁹ / 6×10⁻⁹ | |
| 천왕성·해왕성·TNO | 120 d | 7.2×10⁻⁷ AU | 2.1×10⁻⁸ | 지배 항은 **태양의 반사 운동**(지구·금성 주기 성분이 성긴 격자에서 미해상) |
| Sedna | **120 d** (이전 365 d) | 7.2×10⁻⁷ AU | 2.1×10⁻⁸ | 〃 |
| 태양(SSB) | 30 d | 7.6×10⁻⁹ AU | 1×10⁻⁹ | |

전 천체 합격선: Horizons 직접 조회 대비 위치 **≤ 5×10⁻⁶ AU(약 750km)**, 속도 ≤ 1×10⁻⁷ AU/day(§11.1.3 A). 굵은 간격 5개는 처음 정한 간격이 합격선을 넘어 줄인 값이다.

- 측정 범위: 천체당 격자 사이 24개 시각(`golden_*` 픽스처)이며 근일점 부근 같은 최악 시각을 모두 훑은 것은 아니다. 천체당 1,000점 검증은 릴리스 전에 따로 한다(T-EPH-006R).

**시드 용량 메모(1900-01-01~2100-12-31, 행당 6 × float64 = 48B)** — 1.0.6에서 만드는 명령(`CatalogBuilder build-seed`)을 추가했다. 실제 시드는 만들지 않았고 v0.1.0에도 넣지 않는다. 행 수는 격자 간격으로 계산했고 DB 크기는 같은 크기의 임의 데이터를 `seed.db` 스키마에 넣어 쟀다.

| 대상 | 행 수 | 크기 |
|---|---|---|
| 수성 | 146,829 | 7.0MB |
| 금성 / 지구 / 화성 | 36,709 / 24,473 / 14,684 | 3.6MB |
| 태양 / 목성 / 토성 / 천왕성 / 해왕성 | 2,449 / 2,449 / 1,225 / 614 / 614 | 0.4MB |
| Ceres / TNO·왜소행성·Sedna 8개 | 3,673 / 614 × 8 | 0.4MB |
| 달(2025~2029, 3 h) | 14,609 | 0.7MB |
| **합계** | **253,240** | **원시 12.2MB, `seed.db` 약 13.2MB** |

이전 간격으로는 달을 빼고 92,588행(4.4MB)이었다. 달을 뺀 새 간격은 238,631행(11.5MB)이다. 요청당 2,000행이면 벡터 139건이 필요하고, 여기에 에포크 사다리 조회가 더해진다.

**구현(1.0.6)**: 조회할 때 표시 구간의 양 끝보다 한 격자씩 더 읽으므로, 천체마다 앞뒤로 두 격자를 더 받는다. `build-seed --dry-run`이 계산한 값은 **253,316행, 요청 150건, 원시 12.2MB, `seed.db` 약 13.1MB, 내려받기 약 50.5MB, 8분 이상**이다. 요청 간격은 2초 이상, 분당 20건, 하루 200건으로 제한하고, 멈췄다가 다시 실행하면 받은 곳부터 잇는다. 절차는 [seed/README.md](../seed/README.md)에 있다.

### 5.5.3 창·TTL (궤도 주기별 차등)

| 분류 | 천체 | 캐시 창(현재 기준) | TTL | 요청당 행 수 |
|---|---|---|---|---|
| `moon` | 달 | −15 d … +75 d | 14일 | 720 |
| `planet_inner` | 수성·금성·지구·화성 | −60 d … +730 d | 30일 | 1,580 / 395 / 264 / 158 |
| `small_body` | Ceres | −1 y … +5 y | 90일 | 110 |
| `planet_outer` | 목성·토성·천왕성·해왕성 | −2 y … +10 y | 180일 | 146 / 73 / 37 / 37 |
| `tno` | 명왕성·하우메아·마케마케·에리스·오르쿠스·콰오아·공공 | −2 y … +10 y | 180일 + 해(solution) 변경 감지 | 37 |
| `tno` | 세드나 | −5 y … +20 y | 365일 | 77 |
| `fixed` | 태양(SSB) | −2 y … +10 y | 180일 | 146 |
| `spacecraft` | 사용자 플러그인 | −30 d … +365 d | 7일 | 395 |

- TTL의 의미: 행성 천체력 자체는 변하지 않는다. TTL은 ① 이동하는 "현재" 주변 창을 앞으로 굴리고 ② 소천체 궤도해 갱신(`Soln.date` 변화)을 반영하며 ③ 탐사선 궤적 업데이트를 받기 위한 것이다. 내행성은 창이 짧아 자주, TNO는 창이 길어 드물게 갱신된다.
- 갱신 필요 조건: `now > expires_utc` **또는** `coverage.jd_end − now < 창 앞쪽 길이의 50%` **또는** `now < coverage.jd_start`(시계를 뒤로 돌린 경우) **또는** 해 변경 감지.
- 전체 1회전 요청 수: 달 1 + 내행성 4 + Ceres 1 + 외행성 4 + TNO 8 + 태양 1 = **19건**(+플러그인). 간격 1.5초 기준 약 30초.
- 캐시에 없는 시각은 시드가 받친다. 따라서 **갱신 실패는 사용자에게 보이지 않는다**(상태 배지만 "시드"로 바뀜). 시드가 없는 v0.1.0에서는 케플러 근사가 받치고 "근사"로 표시한다. 갱신은 현재 주변의 창만 받으므로, 창 밖의 타임 머신 시각은 연결되어 있어도 근사다.

### 5.5.4 갱신 스케줄러

```text
RefreshScheduler:
    시작: 기동 60초 후(부팅 러시 회피) 첫 점검, 이후 24h ± 무작위 60분 주기
    실행 조건(모두 참):
        data.fetchEnabled ∧ 네트워크 연결됨 ∧ (종량제 아님 ∨ data.meteredFetch)
        ∧ 정책 상태 ∈ { DesktopVisible_Idle, Occluded }      // 게임·전체화면·배터리 절전 중에는 미룸
        ∧ 서킷 브레이커 != Open ∧ 일일 요청 수 < 200
    작업 큐 우선순위: ① 화면에 보이는 천체 중 만료된 것 ② 달 ③ 내행성 ④ 나머지 ⑤ 플러그인
    직렬 처리: 동시 1건, 요청 간 ≥ 1.5 s (+지터 0~500 ms)
    성공 시: 트랜잭션으로 샘플 upsert + coverage 갱신 + audit 기록 → EphemerisUpdated(bodyId) 게시
             → UiSessionManager가 해당 세그먼트 재전송(UI는 1초 블렌드)
```

- 조건은 천체마다 요청 직전에 다시 확인한다. 조건 때문에 멈추면 24시간을 기다리지 않고 15분 뒤에 다시 확인하며, 멈춘 이유는 바뀔 때만 감사 로그에 남긴다.
- 종량제 여부를 알 수 없으면 종량제로 본다.
- 시계 불연속(§5.4.4)이나 데이터 설정 변경을 받으면 다음 점검을 1분 뒤로 다시 잡는다.
- 요청 간격과 브레이커 차단 시간은 **단조 시계**로 잰다. 벽시계로 재면 시계를 10년 뒤로 돌렸을 때 다음 요청이 10년을 기다린다. 일일 상한은 `[now − 24h, now]` 안의 기록만 세어, 시계를 되돌리기 전의 미래 기록이 상한을 채우지 않게 한다.

### 5.5.5 회복 탄력성 파이프라인

| 구성 요소 | 설정 |
|---|---|
| 타임아웃 | 연결 10s, 전체 30s |
| 재시도 | Transient만, 최대 3회, 지연 `min(6h, 30s × 2ⁿ) × U(0.8, 1.2)` |
| 서킷 브레이커 | Closed → (연속 5회 실패 또는 최근 10건 중 실패율 > 50%) → **Open 15분** → HalfOpen(탐침 1건) → 성공 시 Closed / 실패 시 Open(지속 시간 2배, 상한 6h) |
| 레이트 리미터 | 동시 1, 최소 간격 1.5s, 분당 20건, 일 200건(토큰 버킷). JPL 측 공식 한도는 `[V-11]`에서 확인하고 더 엄격한 쪽을 적용 |
| HTTP | HTTP/2, `Accept-Encoding: gzip`, `Accept: application/json`, 응답 최대 4MB, 리다이렉트는 동일 호스트만 |
| User-Agent | `OrcusSolarSystemWallpaperMachine/<version> (Windows; desktop-wallpaper)` + 배포자가 설정한 연락 URL(선택). **사용자 식별 정보는 넣지 않는다** |
| 무결성 | 서버가 `ETag`를 주면 저장 후 `If-None-Match` 조건부 요청(304 → `not_modified`). Horizons처럼 주지 않는 경우(예상 `[V-11]`) `$$SOE…$$EOE` 블록의 SHA-256을 저장해 변경 여부 판단 |
| TLS | OS 기본 체인 검증, TLS 1.2 이상, 호스트 허용 목록(`ssd.jpl.nasa.gov`, 빌드 도구는 `ssd-api.jpl.nasa.gov` 추가). 핀닝 없음(인증서 교체 대응) |

```
              실패 누적                      15분(×2ⁿ, ≤6h) 경과
   Closed ───────────────► Open ──────────────────────────────► HalfOpen
     ▲                       ▲                                     │
     │        탐침 실패       └─────────────────────────────────────┤
     └──────────────────────────── 탐침 성공 ───────────────────────┘
```

### 5.5.6 보존 정책

| 대상 | 정책 |
|---|---|
| `cache.ephemeris_samples` | 천체별로 `[now − 창 뒤쪽 × 2, coverage 끝]` 밖의 행은 월 1회 정리(시드가 덮는 구간이므로 안전) |
| 플러그인 천체(시드 없음) | 마지막 접근 기준 LRU, `cache.db` 전체 50MB 상한 |
| `fetch_audit_log` | 90일 또는 5,000행 중 먼저 도달하는 쪽 |
| 정리 후 | `PRAGMA incremental_vacuum`(유휴 시), WAL 체크포인트. 새 DB는 첫 마이그레이션 전에 `auto_vacuum = INCREMENTAL`로 만들어야 파일이 실제로 줄어든다 |

## 5.6 정적 카탈로그와 동적 천체력의 분리

| 구분 | 정적 카탈로그 | 동적 천체력 |
|---|---|---|
| 내용 | 한/영 명칭, 분류, 발견 정보, 물리 제원, 색상/알베도, 텍스처 키, 위성 관계, 탐사 이력, 설명, Horizons 지정자, 격자 간격·TTL | 상태 벡터 샘플, 커버리지, 궤도해 ID, 수신 이력 |
| 원본 | `catalog/*.json`(앱 동봉) + `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\catalog.d\*.json`(사용자) | Horizons 응답, `seed.db` |
| 저장 | `app.db`(임포트된 사본) | `cache.db`, `seed.db` |
| 변경 주기 | 앱 릴리스·사용자 편집 | 일~월 |
| 손상 시 | JSON에서 재임포트 | `cache.db` 삭제 후 재생성(시드로 즉시 동작) |

### 5.6.1 임포트와 버전 관리

```text
기동 시 CatalogImporter:
    core ← catalog/core.catalog.json (catalogVersion, sha256)
    if app.db.settings["catalog.core.sha256"] != sha256(core):
        JSON Schema 검증 → 트랜잭션으로 origin='core' 행 전체 교체 → 해시 기록
    for f in catalog.d/*.json (이름순, 파일당 ≤ 1MB, 합계 천체 ≤ 500):
        if hash unchanged: skip
        검증 실패 → 해당 파일만 거부, 사유를 설정 창 "카탈로그" 탭과 로그에 표시
        성공 → origin='user', source_file=f 인 행 교체
    사용자 항목은 core와 body_id가 충돌하면 거부(덮어쓰기 금지), 단 "overrides" 블록으로 표시 속성(색·가시성)만 변경 가능
```

- **스키마 마이그레이션**: `PRAGMA user_version` + `schema_migrations` 표. 전진 전용 SQL 스크립트(`Migrations/NNNN_name.sql`)를 임베드, 실행 전 `app.db.bak-<버전>` 백업. 실패 시 백업 복원 후 안전 모드 안내.
- **카탈로그 스키마 버전**: JSON 최상위 `"schemaVersion": 1`. 로더는 하위 버전을 메모리에서 상향 변환(`CatalogUpgrader`)하고, 상위 버전은 거부.
- **SQLite 직접 추가 경로(FR-05)**: `app.db.bodies`에 `origin='user'`, `source_file IS NULL`인 행을 직접 넣어도 인정한다. 기동 시 JSON과 같은 검증기를 통과해야 활성화되며, 실패 행은 `visible_default = 0`으로 격리하고 로그에 남긴다.

### 5.6.2 플러그인 검증 규칙(요약)

| 항목 | 규칙 |
|---|---|
| `body_id` | `^[a-z0-9_]{2,40}$`, core와 중복 불가 |
| 문자열 | 이름 ≤ 80자, 요약 ≤ 200자, 설명 ≤ 2,000자, 제어문자 금지. UI에서 텍스트 노드로만 렌더 |
| `horizons.command` | `^[0-9A-Za-z =;\-]{1,32}$` |
| 수치 | 유한값, 범위 검사(`0 ≤ e < 10`, `a ≠ 0`, 반지름 > 0 등) |
| 링크 | `https` 스킴만, 허용 도메인(§8.5.4) 외는 저장하되 열지 않음 |
| 텍스처 | `catalog.d\textures\` 하위 상대 경로, PNG/JPEG/WebP, ≤ 2048², ≤ 4MB |
| 천체력 소스 | `horizons`(지정자 필요) 또는 `elements`(요소 필요) 중 하나 이상 |

## 5.7 부가 실시간 계산 항목

모두 UI의 `astro` 모듈(TS, 단일 구현)에서 보간된 상태 벡터로부터 계산한다. `r` = 천체 태양 중심 위치, `v` = 속도, `r_E` = 지구 위치. 상수: `1 AU = 149 597 870.7 km`, `c = 299 792.458 km/s`, `1 AU/day = 1731.456 836 8 km/s`, 광행시 `499.004 783 8 s/AU`, `μ☉ = k² = 2.959 122 082 855 9×10⁻⁴ AU³/day²`, 황도 경사 `ε = 23.439 291 1°`.

| 항목 | 식 | 표시 |
|---|---|---|
| 태양 거리 | `d☉ = \|r\|` | AU(소수 3~4자리), km |
| 지구 거리 | `Δ = \|r − r_E\|` | AU, km |
| 편도 광속 도달 시간 | 태양→천체 `d☉ × 499.0048 s`, 지구↔천체 `Δ × 499.0048 s` | `h m s` (예: 6시간 38분) |
| 순시 공전 속도 | `\|v\| × 1731.4568 km/s`(1차). 교차 검증·요소만 있을 때: vis-viva `v = √(μ(2/r − 1/a))` | km/s |
| 황경/황위(태양 중심, J2000) | `λ = atan2(y, x)`, `β = asin(z/\|r\|)` | 도(소수 2자리) |
| 지구에서 본 방향 | `g = r − r_E` → 적도 좌표로 회전(ε) → `α, δ` | 별자리 판정 입력, 옵션 표시 |
| 현재 별자리 | `(α, δ)`를 B1875.0으로 세차 변환 → IAU 경계표(Roman 1987, 357구간) 조회 | 국문/영문 별자리명 |
| 태양 이각(elongation) | `acos( (−r_E · g) / (\|r_E\| \|g\|) )` | 도, "태양 근처라 관측 불리" 힌트(< 15°) |
| 위상각 | `acos( (r · g) / (\|r\| \|g\|) )` | 도(옵션) |
| 근일점/원일점 진행률 | 상태 벡터 → 접촉 요소: `h = r × v`, `e⃗ = (v × h)/μ − r̂`, `a = 1/(2/r − v²/μ)`, `E`, `M = E − e sin E` → 진행률 `M/2π`, 거리 막대 `(d☉ − q)/(Q − q)` | 진행 막대 + "다음 근일점 YYYY-MM"(`t + (2π − M)/n`) |

- **별자리는 황경 구간 매핑이 아니라 실제 IAU 경계로 판정한다.** 황도 12궁식 구간 매핑은 경사가 큰 천체(명왕성·오르쿠스·에리스·마케마케·하우메아)에서 틀린 답을 낸다 — 이들은 황도대 별자리 밖에 있는 경우가 많다. 경계표(약 11KB)는 `catalog/constellations_b1875.json`으로 동봉.
- 지구 자신의 패널에는 지구 거리·별자리·이각 대신 "관측 기준점"을 표시. 태양 패널의 별자리는 지구에서 본 태양 방향.
- 쌍곡선 궤도(탐사선)는 진행률 대신 "이탈 궤도 · 쌍곡선 초과 속도"를 표시.
- 텔레메트리는 패널이 열려 있는 동안 1Hz로 갱신(§7.2).

## 5.8 위성

| 위성 | 모행성 | NAIF ID | 기본 모드 | 메인 화면 표시 |
|---|---|---|---|---|
| 달 Moon | 지구 | 301 | `horizons`(지구 중심 3h 격자) → 시드(2025~2029) → 저정밀 달 이론 | 옵션(기본: 내태양계 프리셋에서만) |
| 이오·유로파·가니메데·칼리스토 | 목성 | 501~504 | `kepler`(모행성 중심 평균 요소) | 선택 시 |
| 타이탄 Titan | 토성 | 606 | `kepler` | 선택 시 |
| 트리톤 Triton(역행) | 해왕성 | 801 | `kepler` | 선택 시 |
| 카론 Charon | 명왕성 | 901 | `kepler` | 선택 시 |
| 반트 Vanth | 오르쿠스 | — | `schematic`(위치 없음) | 선택 시 |
| 디스노미아 Dysnomia | 에리스 | — | `schematic`(위치 없음) | 선택 시 |
| 히이아카·나마카 | 하우메아 | — | `schematic`(위치 없음) | 선택 시 |
| MK2 (S/2015 (136472) 1) | 마케마케 | — | `schematic`(궤도 미확정 → 위상 표시 없이 존재만) | 선택 시 |
| 웨이워트 Weywot | 콰오아 | — | `schematic`(위치 없음) | 선택 시 |
| 샹류 Xiangliu | 공공 | — | `schematic`(위치 없음) | 선택 시 |

- **합계 15개**: 달 1, 갈릴레이 위성 4, 타이탄, 트리톤, 카론, TNO 위성 7(반트, 디스노미아, 히이아카, 나마카, MK2, 웨이워트, 샹류).
- **TNO 위성 7개는 위치를 계산하지 않는다.** JPL의 위성 평균 요소표와 소천체 위성 API에서 방향까지 갖춘 궤도를 찾지 못했다. `moons.a_km`과 `period_d`는 NULL이고 `GetSegment`는 null을 돌려준다. UI는 위상 없이 존재만 표시한다. 문헌 요소를 출처와 함께 확보하면 카탈로그 값만 채워 `kepler`로 올린다.

- **표시 규칙**: 위성 궤도 반경은 실제 비율로는 화면에서 모행성 스프라이트 안에 묻힌다. 메인 화면에서는 **도식 반경**(`모행성 렌더 반경 × (2.2 + 0.9 × 순번)`)에 실제 위상각으로 배치한다. 실제 비율의 위성계는 패널의 "위성계 미니 다이어그램"에서 보여 준다.
- **`kepler` 모드**: 모행성 중심 평균 요소(`a_km, e, period_d, inc, node, argp, m0, epoch`). 기준면이 모행성 적도/라플라스면이면 카탈로그의 극 방향(`pole_ra_deg`, `pole_dec_deg`)으로 황도 J2000에 회전. 위상 오차는 수 도 수준까지 누적될 수 있어 패널에 "도식적 위치" 주석을 단다.
- **정밀 모드(옵션 `moons.precise`)**: NAIF ID가 있는 위성은 Horizons `CENTER='500@<모행성>'`, 간격 = 주기/48, 창 ±3일로 수신. 반트 등 TNO 위성의 Horizons 제공 여부는 `[V-12]`.
- **저정밀 달 이론(최종 폴백)**: Meeus 계열 주요 항 절단식(경도 약 0.3°급). 결과가 당일 황도 기준이므로 일반 세차 `λ_J2000 = λ_date − 1.396971°·T − 0.0003086°·T²`(T = J2000 기준 세기)로 보정.

## 5.9 세그먼트 푸시와 소스 선택

```text
function GetSegment(body, center, jdFrom, jdTo) -> SampleSegment
    grid ← AlignToGrid(jdFrom − step, jdTo + step, body.step)        // 양끝 1칸 여유(보간 경계)
    rows ← cache.Query(body, center, grid)                            // ① Horizons 수신분
    if rows covers grid: return Segment(rows, source = "horizons")
    rows ← seed.Query(body, center, grid)                             // ② 시드(세그먼트 BLOB 슬라이스)
    if rows covers grid: return Segment(rows, source = "seed")
    el ← elements.Nearest(body, mid(grid))                            // ③ 케플러로 같은 격자 생성
    if el != null: return Segment(grid.Select(t => Propagate(el, t)), source = "kepler")
    return Unavailable                                                // 천체 숨김 + 로그
```

- 하나의 세그먼트는 **단일 소스**로만 구성한다(구간 중간에서 소스가 섞이면 미세한 불연속 발생). 소스가 바뀌면 UI는 1초 동안 이전 위치에서 새 위치로 블렌드.
- 정확도 등급: `horizons`·`seed` → **정밀**, `kepler` → **근사**(행성을 표 2로 계산한 2051~2100년은 `approx-longterm`). HUD의 데이터 배지와 패널 출처 표기에 반영.
- **실시간 모드 창**: 각 WebView가 구독한 천체에 대해 `now − 40d … now + 400d`를 한 번 보내고 하루 1회 굴린다.
- **타임 머신**: ① 요청 시각 ±2년 창을 즉시 전송 ② 백그라운드로 시드 전 구간(1900~2100, 달 제외, Float64 약 11.5MB)을 512KB 청크로 순차 전송(취소 가능). 완료 후에는 스크럽에 IPC가 필요 없다.
- 구독 관리: 레이어는 표시 중인 전 천체, 패널은 `{선택 천체, 그 위성, 지구, 태양}`만 구독.

---

# 6. 좌표 투영·비선형 스케일링 및 시각화 렌더링 설계

## 6.1 거리 스케일 모델

### 6.1.1 문제

표시 대상 거리: 수성 0.39 AU ~ 해왕성 30 AU(77배), 명왕성·오르쿠스 30~48 AU, 에리스·공공 약 90~100 AU, 세드나 현재 약 83 AU·원일점 약 937 AU(2,400배). 1920×1080에서 쓸 수 있는 반경은 작업 표시줄(48px)·여백(24px)·라벨 거터(24px)를 빼면 **R_max ≈ 468px**(탑다운). 선형 스케일이면 해왕성을 468px에 둘 때 수성은 6px로 태양 스프라이트 안에 묻힌다.

설계 제약:

- **C1 단조성**: `r₁ < r₂ ⇒ ρ(r₁) < ρ(r₂)`. 궤도 교차 관계(명왕성–해왕성)가 뒤집히지 않아야 한다.
- **C2 최소 간격**: 인접 행성 궤도(수성–금성–지구–화성–목성)의 화면 간격 ≥ **22px @1080p·100%**. 히트 영역과 라벨이 구분되는 하한.
- **C3 연속·매끄러움**: 이심 궤도가 구간 경계에서 꺾여 보이지 않도록 C¹ 연속.
- **C4 방향 보존**: 황경·황위는 왜곡하지 않는다(위치의 "각도"는 실제 그대로).

### 6.1.2 모델 비교 (R_max = 468px 기준 계산값)

| 모델 | 식 | 8행성(r_max 32 AU) 최소 간격 | Kuiper+(105 AU) | 심우주(1000 AU) | 평가 |
|---|---|---|---|---|---|
| 거듭제곱 γ=0.5 | `ρ = R·(r/r_max)^γ` | 12.4px ✗ (금성–지구) | 6.9px ✗ | 2.2px ✗ | 단순하지만 내행성이 뭉침. 범위 8.5배인 내태양계에는 적합 |
| 로그 r₀=0.25 | `ρ = R·ln(1+r/r₀)/ln(1+r_max/r₀)` | 24.1px ✓ | 19.4px ✗ | 14.1px ✗ | 8행성까지는 양호, 범위가 커지면 C2 위반 |
| **구간별 로그(PCHIP)** | `u = ln(1+r/r₀)`, `ρ = R·PCHIP(u; 매듭표)` | **30.4px ✓** | **23.4px ✓** | **22.4px ✓** | 제약을 매듭으로 직접 보장. 프리셋마다 표 필요 |

**결정(ADR-008)**: 프리셋 기본 법칙은 구간별 로그. `view.scaleLaw`로 `log`/`power`를 고를 수 있게 하되(교육용 비교), C2 위반 시 설정 창에 경고를 띄운다. 보간은 로그 영역 `u`에서의 Fritsch–Carlson 단조 3차(PCHIP)로 C1·C3 충족.

**개정(1.0.3)**: `view.scaleLaw`의 기본값은 `linear`(1 AU의 길이가 어디서나 같음)이고 `piecewise`는 "가독성 압축" 전환으로 둔다. 선형에서는 내행성이 태양 곁에 몰려 C2를 지킬 수 없으므로 다음으로 보완한다.

- 확대(0.5~1000배, 휠은 커서 기준)와 끌어서 이동. 투영이 중심 거리에 반경을 곱하는 꼴이라 어떤 법칙에서도 확대는 닮음 변환이다.
- `내태양계 선형` 단추 하나로 프리셋과 법칙을 함께 바꾼다.
- 히트 영역이 겹치면 §4.8의 클러스터 목록에서 고른다.

### 6.1.3 프리셋 정의

`f` = R_max에 대한 비율. 괄호는 R_max = 468px일 때의 px.

**① `inner` 내태양계** — 법칙: 거듭제곱 γ=0.6, r_max = 3.3 AU

| 수성 0.387 | 금성 0.723 | 지구 1.000 | 화성 1.524 | Ceres 2.77 |
|---|---|---|---|---|
| 0.276 (129) | 0.402 (188) | 0.489 (229) | 0.629 (294) | 0.900 (421) |

표시: 태양, 수성~화성, 달(옵션), Ceres, 소행성대.

**② `planets8` 8행성 표준(기본값)** — 법칙: 구간별 로그, r_max = 32 AU

| r [AU] | 0 | 0.387 | 0.723 | 1.000 | 1.524 | 2.77 | 5.203 | 9.537 | 19.19 | 30.07 | 32 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| f | 0 | 0.185 | 0.265 | 0.330 | 0.400 | 0.490 | 0.610 | 0.730 | 0.860 | 0.965 | 1.000 |
| px | 0 | 87 | 124 | 154 | 187 | 229 | 285 | 342 | 402 | 452 | 468 |

표시: 태양, 8행성, Ceres, 소행성대. r_max 밖 천체는 숨김.

**③ `kuiper` 왜소행성 확장(Kuiper+)** — 법칙: 구간별 로그, r_max = 105 AU

| r [AU] | 0 | 0.387 | 0.723 | 1.000 | 1.524 | 2.77 | 5.203 | 9.537 | 19.19 | 30.07 | 39.5 | 50 | 68 | 105 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| f | 0 | 0.135 | 0.195 | 0.245 | 0.300 | 0.365 | 0.460 | 0.550 | 0.650 | 0.740 | 0.800 | 0.860 | 0.925 | 1.000 |
| px | 0 | 63 | 91 | 115 | 140 | 171 | 215 | 257 | 304 | 346 | 374 | 402 | 433 | 468 |

표시: ② + 명왕성, 하우메아, 마케마케, 에리스, 오르쿠스, 콰오아, 공공, 카이퍼 벨트. 세드나는 현재 거리가 r_max 안이면 본체 표시, 궤도는 경계에서 페이드아웃.

**④ `deep` 심우주(Sedna 포함)** — 법칙: 구간별 로그, r_max = 1000 AU

| r [AU] | 0 | 0.387 | 0.723 | 1.000 | 1.524 | 2.77 | 5.203 | 9.537 | 19.19 | 30.07 | 50 | 100 | 300 | 1000 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| f | 0 | 0.100 | 0.150 | 0.198 | 0.246 | 0.292 | 0.342 | 0.405 | 0.478 | 0.546 | 0.620 | 0.720 | 0.850 | 1.000 |
| px | 0 | 47 | 70 | 93 | 115 | 137 | 160 | 190 | 224 | 256 | 290 | 337 | 398 | 468 |

표시: 전 천체 + 세드나 전체 궤도.

- 매듭표는 `catalog/scale_presets.json`에 데이터로 둔다(코드 수정 없이 튜닝). 로더는 C1(단조)·C2(최소 간격)를 검증하고 위반 표는 거부한다(T-REN-001).
- 프리셋 전환은 두 함수의 `f`를 600ms 동안 보간해 모든 천체·궤도가 연속적으로 변형되게 한다.
- 해상도가 달라져도 `f`는 그대로, R_max만 달라진다. 720p처럼 R_max가 작아 C2가 깨지면 라벨 밀도를 낮추고 클러스터 선택에 의존한다(경고 없음).

## 6.2 레이아웃: 중심과 R_max

```text
입력: safeZone(§7.4), view(topdown | tilt), α(카메라 고도각), 사용자 centerOffset, layoutScale
gutter    = 24px × scale                 // 라벨이 잘리지 않을 외곽 여유
zHeadroom = 0.28 × R (tilt 전용)          // 경사 궤도가 위아래로 튀어나올 여유(명왕성 17°, 에리스 44°는 클리핑 허용)

topdown:  R_max = min(safe.w, safe.h) / 2 − gutter
tilt:     R_max = min( safe.w/2 − gutter , (safe.h/2 − gutter) / (sin α + 0.28·cos α) )
center    = safe.center + centerOffset ⊙ safe.size        // centerOffset ∈ [−0.3, 0.3]²
R_max     = R_max × layoutScale                            // 0.6 ~ 1.0
```

1080p·작업 표시줄 하단·아이콘 띠 없음: 탑다운 R_max = 468px, 틸트(α=30°) R_max = min(912, 468/0.742) = 631px → **틸트 뷰는 와이드 화면을 더 넓게 쓴다**(가로 반경 631px, 세로 반경 315px).

## 6.3 3D 위치와 뷰 모드

### 6.3.1 방향 보존 방사 리매핑 + 정사영

```text
입력: r = (x, y, z) [AU], 태양 중심 ECLIPJ2000
d  = |r|;  if d == 0: return center
ρ  = R_max × f(d)                                   // §6.1
q  = (ρ / d) × (x, y, z × zExag)                    // 방향 보존(황경·황위 불변). zExag 기본 1.0 (1.0~2.0)

// 방위각 φ(기본 0°), 카메라 고도각 α(탑다운 90°, 틸트 기본 30°)
X' =  q.x·cos φ + q.y·sin φ
Y' = −q.x·sin φ + q.y·cos φ
screen.x = center.x + X'
screen.y = center.y − (Y'·sin α + q.z·cos α)
depth    = −Y'·cos α + q.z·sin α                    // 클수록 카메라에 가까움 → 그리기 순서
```

- **방위 규약**: +X(춘분점 ♈ 방향)가 화면 오른쪽, 황도 북극에서 내려다봄 → 행성은 **반시계 방향**으로 공전.
- `z`에도 같은 방사 배율을 적용하므로 황위가 보존된다. 명왕성(i=17°)·오르쿠스(20.6°)·마케마케(29°)·에리스(44°)·하우메아(28°)의 높이가 과장 없이도 틸트 뷰에서 뚜렷하다.
- 이 함수(`project()`)는 **천체, 궤도 정점, 히트 영역, 라벨 앵커가 모두 공유**한다. 렌더 좌표와 히트 좌표가 어긋날 수 없다(T-REN-004).

### 6.3.2 뷰 모드

| 모드 | α | 특징 | 보조 표현 |
|---|---|---|---|
| `topdown` 정투영 탑다운(기본) | 90° | 황도 북극 시점. 거리·위상 판독이 쉬움. 경사는 보이지 않음 | 선택 천체에 한해 황위 값을 라벨에 병기 |
| `tilt` 틸트 아이소메트릭 | 30°(설정 20~60°) | 황도면이 타원으로 눕고 경사 궤도가 면 위아래로 드러남 | **드롭 라인**: 천체에서 황도면 투영점까지 수직선(면 아래는 점선). 황도면 격자 원 |

전환은 α를 500ms 동안 보간(ease-in-out). 전환 중에만 60FPS, 끝나면 온디맨드로 복귀.

## 6.4 렌더링 레이어 스택

아래에서 위 순서. "캐시"는 오프스크린 렌더 타깃(RT)에 한 번 그려 두고 재사용함을 뜻한다.

| # | 레이어 | 내용 | 기법 | 다시 그리는 조건 | 캐시 |
|---|---|---|---|---|---|
| L0 | 심우주 배경 | 기준색 그라데이션, 별(결정적 시드, 밝기 3등급 약 2,500개), 은은한 성운 노이즈, 황도면 격자 원(옵션), ♈ 방향 눈금(옵션) | Points + 풀스크린 셰이더 | 크기·DPI·테마·밝기·(격자) 프리셋/뷰 변경 | **RT-A** |
| L1 | 입자 띠 | 소행성대(2.1~3.3 AU, 약 3,000점), 카이퍼 벨트(30~50 AU, 약 4,000점). 통계적 장식(개별 실제 천체 아님) | Points, 방사 리매핑 적용 | 프리셋·뷰·크기 변경 | **RT-A**(L0와 합침) |
| L2 | 궤도선 | 공전 궤도, 위상 그라데이션, 근일점(q)/원일점(Q) 마커, 선택 궤도의 승교점/강교점 | 스크린 스페이스 쿼드 라인(굵기·AA 일정), 정점 속성 `phase` + 유니폼 `currentPhase` | 천체 이동 ≥ 0.5px, 선택/호버 변경, 프리셋·뷰 변경 | **RT-B** |
| L3 | 천체 본체 | 태양(코로나 스프라이트), 행성·왜소행성 구체(태양 방향 음영, 텍스처, 대기 림), 토성·하우메아 고리, 글로우 | 빌보드 쿼드 + 임포스터 구체 프래그먼트 셰이더 | L2와 동일 + 호버 애니메이션 | 없음(저비용) |
| L4 | 위성 미니 마커 | 선택/옵션 시 위성 점과 도식 궤도 | Points + 얇은 원 | 선택 변경, 60초 틱 | 없음 |
| L5 | 라벨·하이라이트 | 천체 라벨, 호버 링, 선택 링, 드롭 라인 수치, 툴팁 | **DOM**(절대 배치, `transform`만 변경) | 위치 변경 ≥ 1px, 호버/선택 | 컴포지터 |
| L6 | HUD | 시계(날짜·시각·시간대), SIM 배지, 데이터 출처 배지, 범례(옵션), Safe Zone 가드(디버그) | **DOM** | 1Hz(시계), 상태 변경 | 컴포지터 |

한 프레임의 구성: `blit(RT-A) → blit(RT-B) → draw(L3, L4)`. 유휴 실시간 모드에서는 60초에 한 번, 그나마도 RT-A는 재사용.

## 6.5 가독성과 히트테스트

### 6.5.1 렌더 크기(실제 각지름과 무관)

> **개정(1.0.3)**: 아래 압축 공식 대신 천체끼리의 실제 반지름 비율을 지킨다. 표는 처음 설계의 기록이다.
>
> - 크기 = `(R_km / R_지구) × 지구 px`. 기본(100%)의 지구 px은 이웃한 두 행성이 나란히 와도 닿지 않는 가장 큰 값이고, 6px × ∛확대를 넘지 않는다. `view.bodySize`로 50~300%와 실제 1배(거리와 같은 축척, 점)를 고른다.
> - 태양은 지구의 109배라 따로 그린다. 코어는 수성 궤도 반경의 45% 이하이고 코로나를 두른다. `layers.sunTrueSize`를 켜면 행성과 같은 배율의 원을 겹쳐 보여 준다.
> - 반지름이 NULL인 천체는 배율과 상관없이 1px 점과 분류 고리로 표시하고 툴팁과 패널에 "크기 자료 미확인"을 적는다.

```text
r_render(body) = clamp( 3.0 × (R_km / 1000)^0.33 , 3.0 , 14.0 ) × sizeScale × dprAdjusted      [논리 px]
태양 = 20px 고정(코로나 포함 시각 반경 ~34px)
```

| 천체 | R_km | r_render | 천체 | R_km | r_render |
|---|---|---|---|---|---|
| 수성 | 2,440 | 4.0 | 목성 | 69,911 | 12.2 |
| 금성 | 6,052 | 5.4 | 토성 | 58,232 | 11.5 (+고리) |
| 지구 | 6,371 | 5.5 | 천왕성 | 25,362 | 8.7 |
| 화성 | 3,390 | 4.5 | 해왕성 | 24,622 | 8.6 |
| 명왕성 | 1,188 | 3.2 | 에리스 | 1,163 | 3.2 |
| Ceres·하우메아·마케마케 | 470~780 | 3.0(하한) | 위성 | — | 2.0 |

- 왜소행성·후보는 3px 본체가 별과 혼동되지 않도록 **분류 마커**를 덧붙인다: 본체 + 반경 +3px의 1px 링(왜소행성: 실선, 후보: 점선). 색각에 의존하지 않는 구분(§7.5).
- 반지름이 NULL인 천체(현재 오르쿠스·콰오아·공공·세드나)는 하한 3.0px로 그린다.
- `sizeScale` 설정 0.75~1.5.

### 6.5.2 히트 영역

```text
r_hit = clamp( r_render + 8 , 16 , 24 ) × scale     // 최소 지름 32px(논리)
태양 r_hit = 24,  위성 r_hit = 12
```

> **개정(1.0.3)**: 천체를 크게 그릴 수 있게 되어 `r_hit = max(16, r_render + 5)`, 태양은 `max(20, r_render + 5)`로 바꿨다. 위성도 최소 16px이다.

- 실제 그려진 크기와 무관하게 **최소 반경 16px**을 보장. 3px짜리 오르쿠스도 지름 32px 표적이 된다.
- 히트 영역이 겹치는 것은 허용하고 §4.8의 최근접 규칙·클러스터 선택으로 해소한다.
- 고리(토성)는 히트 영역을 넓히지 않는다(본체 기준).

### 6.5.3 겹침 시 그리기 순서

1. `depth`(§6.3) 오름차순 — 먼 것 먼저.
2. 동률(탑다운에서는 전부 0)이면 우선순위: 태양 < 큰 행성 < 작은 행성 < 왜소행성 < 후보 < 위성 < 탐사선 < **호버 대상** < **선택 대상**. 작은 천체가 큰 천체에 가려지지 않게 하고, 상호작용 대상은 항상 맨 위.
3. 겹친 천체의 라벨은 하나의 **클러스터 라벨**("지구 외 2")로 합친다.

## 6.6 궤도선

| 항목 | 사양 |
|---|---|
| 형상 | 현재 상태 벡터에서 구한 **접촉 타원**(천체가 선 위에 정확히 놓임). 이심 근점 이각 E를 균등 분할: e < 0.3 → 256점, e < 0.7 → 384점, 그 이상 → 512점. 각 정점을 3D로 만든 뒤 `project()` |
| 재계산 | 실시간: 하루 1회. 타임 머신: 시뮬레이션 시간이 주기의 1% 이상 이동했을 때 |
| 굵기 | 기본 1.25px, 호버 1.75px, 선택 2.5px(논리 px, 스크린 스페이스 일정) |
| 위상 그라데이션 | 정점 속성 `phase ∈ [0,1)`(평균 근점 이각/2π). 프래그먼트: 천체 현재 위상에서 **뒤쪽으로 60%** 구간을 밝게→어둡게 감쇠(지나온 길이 꼬리처럼 보임), 앞쪽은 기본 밝기의 45%. 유니폼만 바꾸므로 천체가 움직여도 지오메트리 재생성 없음 |
| 마커 | 근일점 `q`(작은 ▲), 원일점 `Q`(작은 ▽). 기본은 선택/호버 궤도에만. 선택 궤도에는 승교점 ☊·강교점 ☋ 추가 |
| 분류 표현 | 행성: 실선 / 왜소행성: 파선(6-4) / 후보: 점선(2-4) / 탐사선: 실제 샘플 궤적("trail") |
| 클리핑 | r > r_max 구간은 마지막 4% 반경에서 알파 페이드. 세드나는 ③에서 일부만, ④에서 전체 |
| 포커스 | 선택 시 해당 궤도 100% + 글로우, 나머지 궤도 35%로 딤(300ms). 틸트 뷰에서는 황도면 아래 구간을 60% 밝기로 구분 |
| 쌍곡선 | 원뿔곡선 대신 수신된 샘플 궤적을 그대로 폴리라인으로 |

## 6.7 천체 본체 셰이딩

> **구현(1.0.3)**: Three.js 없이 WebGL2로 그린다. 타원체, 고리, 대기를 광선으로 구하고 자전축과 본초 자오선은 IAU WGCCRE 2015 값을 쓴다. 고리와 본체는 서로 그림자를 드리운다. 아틀라스 대신 천체별 1K~2K 지도를 화면에 필요할 때 읽고 40MB를 넘으면 오래된 것부터 지운다. 천왕성 고리는 v1.1에서 앞당겼고 하우메아 고리는 아직 없다. 호버할 때 1.18배로 키우지 않는다(크기 비율 유지). WebGL2가 없으면 Canvas 2D로 그린다. 지도의 출처는 [ASSETS_ATTRIBUTION.md](ASSETS_ATTRIBUTION.md)에 있다.

| 요소 | 방법 |
|---|---|
| 구체 | 쿼드 UV → 원판 내부 판정 → 법선 `n = (u, v, √(1−u²−v²))`. 메시 없음, 어떤 크기에서도 매끈 |
| 태양광 음영 | 광원 방향 = 화면 공간에서 천체→태양 벡터(+ 약한 시선 성분). 램버트 + 부드러운 명암 경계. 탑다운에서 모든 행성의 낮 반구가 태양을 향함 |
| 텍스처 | 등장방형 맵을 법선→경위도로 조회, 자전각 = `(t / 자전주기)·2π`(실시간에서는 사실상 정지, 타임 머신·패널 썸네일에서 드러남). 아틀라스 2048×2048 1장(목성·토성·지구 1024×512, 나머지 512×256) |
| 실제 영상이 없는 천체 | 하우메아·마케마케·에리스·오르쿠스·콰오아·공공·세드나는 카탈로그 색·알베도 기반 **절차적 노이즈**. 패널에 "표면 표현은 상상도(실측 영상 없음)" 명시 |
| 대기 림 | 금성·지구·타이탄: 가장자리 프레넬 글로우(색은 카탈로그) |
| 고리 | 토성: 별도 쿼드 + 고리 텍스처, 고리면 법선은 카탈로그 극 방향에서 계산. **뒤쪽 반 → 본체 → 앞쪽 반** 순서로 그려 차폐 표현. 하우메아: 얇은 단일 고리. 천왕성·해왕성·콰오아 고리는 v1.1 |
| 글로우 | 본체 뒤 가산 혼합 방사형 스프라이트(전면 블룸 패스 없음). 태양은 2겹 코로나 |
| 호버/선택 | 스케일 1.0→1.18(140ms), 글로우 강도 ×1.6, DOM 링 |

## 6.8 애니메이션·전환·캐싱

### 6.8.1 렌더 스케줄러(UI)

```text
RenderScheduler
    dirty: { static(RT-A), orbits(RT-B), bodies, overlay }
    requestFrame(reason): rAF가 예약되어 있지 않으면 예약
    onFrame(ts):
        if ts − lastFrame < 1000/fpsCap: 재예약 후 return           // Host가 내려준 상한 준수
        dirty 플래그에 해당하는 것만 갱신 → 합성 → 플래그 해제
        if animations.active or simPlaying: 재예약                   // 그 외에는 예약하지 않음(유휴 = 0 FPS)
    sceneTick: 실시간 모드 60초 타이머 → dirty.bodies (+ 이동 ≥ 0.5px이면 dirty.orbits)
```

### 6.8.2 전환 사양

| 전환 | 시간 | 곡선 | 비고 |
|---|---|---|---|
| 호버 확대·글로우 | 140ms | ease-out | 해제 100ms |
| 툴팁 페이드 | 인 120ms / 아웃 80ms | ease-out | |
| 선택 궤도 포커스 | 300ms | ease-in-out | |
| 프리셋 전환 | 600ms | ease-in-out | `f` 보간(§6.1.3) |
| 뷰(틸트) 전환 | 500ms | ease-in-out | α 보간 |
| 데이터 소스 전환 | 1000ms | linear | 위치 블렌드(통상 2px 이내) |
| 시간 점프(큰 Δt) | 250ms 크로스페이드 | — | 천체가 화면을 가로질러 "날아가는" 모습 방지 |
| 시계 불연속·절전 복귀 | 0ms(스냅) | — | |

천체 이동 자체는 연속 시간의 함수(Hermite)라 별도 보간이 필요 없다. `prefers-reduced-motion` 또는 `a11y.reducedMotion`이면 모든 시간을 0으로.

### 6.8.3 정적 레이어 캐시 무효화 매트릭스

| 이벤트 | RT-A(배경·띠) | RT-B(궤도) | 히트 영역 | 라벨 배치 |
|---|:-:|:-:|:-:|:-:|
| 60초 틱(이동 < 0.5px) | — | — | — | — |
| 60초 틱(이동 ≥ 0.5px) | — | ● | ●(≥1px일 때) | ● |
| 호버/선택 변경 | — | ● | — | — |
| 프리셋·뷰 전환 | ● | ● | ● | ● |
| 크기·DPI·Safe Zone 변경 | ● | ● | ● | ● |
| 테마·밝기 변경 | ● | ● | — | — |
| 레이어 토글(띠·격자) | ● | — | — | — |
| 타임 머신 재생 중 | — | ●(위상 유니폼만) | ●(스로틀 10Hz) | ●(스로틀 10Hz) |
| WebGL 컨텍스트 복구 | ● | ● | — | — |

`webglcontextlost` → 렌더 중지, `webglcontextrestored` → 리소스 재생성 후 전체 dirty. 복구 실패 시 `ui.error.report` → Host가 컨트롤러 재생성.

## 6.9 라벨 배치

- 후보 위치 8곳(우, 우상, 우하, 좌, 좌상, 좌하, 상, 하), 천체와 간격 `r_render + 6px`.
- 우선순위 순(선택 > 호버 > 행성 > 왜소행성 > 후보 > 위성)으로 탐욕 배치. 충돌 검사 대상: 다른 라벨, 천체 스프라이트, **아이콘 점유 사각형**(Host가 `host.layout.sync`로 전달), HUD, Safe Zone 경계.
- 이전 프레임 슬롯을 우선 유지(히스테리시스)해 라벨이 떨리지 않게 한다.
- 자리를 못 찾으면 숨긴다(호버하면 툴팁이 대신함). `layers.labels = auto | all | none`.
- 라벨 구성: 국문 이름(UI 언어가 영어면 영문). 폰트 12px(논리)×텍스트 스케일, 반투명 판 `rgba(8,10,18,0.55)`.

## 6.10 품질 등급

| 등급 | 조건(자동) | MSAA | 렌더 스케일 | 텍스처 | 별·띠 입자 |
|---|---|---|---|---|---|
| High | 물리 픽셀 ≤ 2.5MP ∧ 외장 GPU | 4× | 1.0 | 아틀라스 2048 | 100% |
| Medium | 물리 픽셀 ≤ 6MP 또는 배터리 | 끔(+셰이더 에지 AA) | 1.0 | 2048 | 70% |
| Low | 그 외(4K 내장 GPU 등), 원격 세션 | 끔 | 0.75 | 1024 | 40%, 성운 끔 |

- 기준 하드웨어(GTX 1050, 1080p)는 High. `render.quality`로 수동 지정 가능.
- WebGL 컨텍스트 옵션: `alpha: false`, `antialias`(등급별), `powerPreference: "low-power"`(이중 GPU 노트북에서 내장 GPU 선호), `preserveDrawingBuffer: false`, `desynchronized: false`.
- GPU 판별은 `WEBGL_debug_renderer_info` 문자열을 UI에서만 사용하고 로그에는 벤더 분류(nvidia/amd/intel/other)만 남긴다.

---

# 7. UX / UI 상세 사양

## 7.1 Hover 툴팁

> **추가(1.0.3)**: 본체의 화면 반경이 50px보다 작으면 툴팁 맨 위에 148px 확대 구체를 붙인다. 자전과 태양광 방향은 본 화면과 같고, 실측 지도가 아니면 "상상도"라고 적는다. 그만큼 높이가 약 300px로 늘었다.

| 항목 | 사양 |
|---|---|
| 표시 지연 | 하이라이트 링 0ms(진입 즉시), 툴팁 `T_dwell` = 90ms(설정 0~500ms) |
| 페이드 | 인 120ms(불투명도 0→1, 4px 슬라이드), 아웃 80ms |
| 해제 | 영역 이탈 60ms 유예 후, 또는 버튼 누름·게이트 실패 시 즉시 |
| 기준점 | 커서가 아니라 **천체 중심**(커서를 따라다니지 않음). 천체와의 간격 `r_render + 12px` |
| 배치 순서 | 우상 → 우하 → 좌상 → 좌하 → 상 → 하. Host가 계산해 `hoverEnter`에 실어 보냄 |
| 반전 보정 | 후보 사각형이 ① 모니터 Safe Zone 밖 ② 작업 표시줄·자동 숨김 피크 영역 ③ 아이콘 점유 사각형과 교차하면 다음 후보. 추가로 후보 사각형의 네 모서리+중심에서 `WindowFromPoint`가 바탕화면이 아니면(다른 창에 가려짐) 다음 후보 |
| 크기 | 최대 폭 300px, 높이 약 96~124px(논리). UI가 실제 크기를 `ui.hitRegions.sync.tooltipSizePx`로 Host에 보고 |
| 갱신 | 표시되는 동안 거리 값 1Hz 갱신 |
| 겹침 | "+N개 겹침 · 클릭하여 선택" 배지 |
| 소재 | 다크 반투명 판 `rgba(12,14,22,0.88)` + 1px 테두리 `rgba(255,255,255,0.10)` + 그림자. 레이어 내부 DOM이므로 백드롭 블러는 사용하지 않음(비용) |

콘텐츠 필드(수치는 형식 예시):

```
┌────────────────────────────────────────┐
│ ● 오르쿠스  Orcus                       │  색 점 · 국문 이름(굵게 15px) · 영문 이름(보조색 12px)
│ [왜소행성 후보] [플루티노 2:3]           │  분류 칩(1~2개)
│ 태양 거리  47.83 AU                     │  실시간 값(소수 2자리)
│ 위성 반트(Vanth) · 명왕성의 거울 궤도    │  요약 배지(카탈로그 badges, 최대 2개)
│ 클릭하여 상세 정보            ◦ 정밀     │  힌트 · 데이터 등급 점(정밀/근사)
└────────────────────────────────────────┘
```

## 7.2 Click 상세 정보 패널

### 7.2.1 형태

| 모드(`panel.mode`) | 설명 |
|---|---|
| `card`(기본) | 클릭한 천체 옆에 뜨는 플로팅 카드. 폭 380px(340~460), 높이는 콘텐츠에 맞추되 최대 `min(720px, 작업 영역 − 48px)`, 초과분은 내부 스크롤 |
| `drawer` | 작업 영역 좌/우 가장자리에 붙는 전체 높이 서랍(폭 400px) |

반응형: 작업 영역 높이 < 600px이면 섹션을 접힌 아코디언으로 시작. 폭 < 360px이면 2열 그리드를 1열로.

### 7.2.2 정보 계층

| 순서 | 섹션 | 필드 | 갱신 | 출처 |
|---|---|---|---|---|
| 1 | **헤더** | 썸네일(96px 구체 렌더), 국문/영문 이름, 지정명 `(90482) Orcus`, 분류 칩, 발견(연도·발견자), 고정(📌)·닫기(×) 버튼 | 정적 | 카탈로그 |
| 2 | **실시간 텔레메트리** | 태양 거리(AU / km), 지구 거리(AU / km), 광속 도달 시간(태양→천체, 지구↔천체 편도), 공전 속도(km/s), 황경·황위(태양 중심 J2000), 현재 별자리(지구에서 본), 태양 이각, 근일점 진행 막대 + 다음 근일점 시기 | **1Hz** | `astro` 모듈(§5.7) |
| 3 | **궤도** | 미니 다이어그램(SVG): 초점에 태양을 둔 실제 형태의 타원, q/Q 마커, 현재 위치, 비교용 지구·해왕성 궤도. **이심률 막대**(0~1, 원↔길쭉), **경사각 게이지**(측면도), 요소 목록 a·e·i·Ω·ω·주기 | 하루 1회 | 접촉 요소 |
| 4 | **물리 제원** | 지름, 질량, 표면 중력, 밀도, 자전 주기, 공전 주기, 자전축 기울기, 표면 온도(최저/평균/최고), 대기·구성, 알베도 | 정적 | 카탈로그 |
| 5 | **위성** | 위성계 미니 다이어그램(실제 비율, 현재 위상) + 목록(이름, 지름, 궤도 반경, 주기). 예: Pluto–Charon(이중계 주석), Orcus–Vanth. 항목 클릭 → 해당 위성 패널 | 1분 | 카탈로그 + §5.8 |
| 6 | **탐사·관측** | 미션 타임라인(연도, 미션명, 기관, 유형: 근접 통과/궤도선/착륙/관측, 상태), 관측 메모, 외부 링크 버튼 | 정적 | 카탈로그 |
| 7 | **출처·정확도** | 데이터 소스(JPL Horizons 수신일·궤도해 ID / 시드 / 케플러 근사), 정확도 등급, 절차적 표면 표현 고지, "텍스트로 복사" | 소스 변경 시 | Host 상태 |

- 값이 없는 필드는 행을 숨기지 않고 "미상" 또는 "불확실(범위)"로 표시한다(예: 오르쿠스 자전 주기). 모르는 것을 모른다고 보여 준다.
- 단위: `panel.units = metric`(기본). AU는 소수 3~4자리, km는 천 단위 구분, 큰 값은 `×10ⁿ` 대신 "만/억 km"(국문) · "million km"(영문) 병기 옵션.
- 폴백 소스일 때: 거리 km 유효숫자 축소 + "근사" 배지(§5.3.4).

### 7.2.3 동작

**구현(1.0.6)**: 카드형 패널의 고정, 닫기, 외부 링크까지 만들었다. 서랍형 패널과 텍스트 복사는 없다.

| 동작 | 사양 |
|---|---|
| 열기 | 클릭 확정 즉시. 웜 상태 목표 ≤ 150ms. 페이드+8px 슬라이드 120ms |
| 궤도 강조 | 열림과 동시에 Host가 레이어에 `host.selection.sync` → 해당 궤도 포커스(§6.6) |
| 닫기 | ESC, ×, 빈 바탕화면 클릭, 포그라운드 이탈(§4.9.4). 닫히면 궤도 강조 해제 |
| 고정 | 📌 토글 → 최상위(Topmost) 유지, 라이트 디스미스 면제. 고정 상태는 세션 내 유지(재시작 시 해제) |
| 내용 전환 | 다른 천체 클릭 시 창 유지, 내용 150ms 크로스페이드, 필요하면 재배치 |
| 스크롤 | 내부 스크롤(휠·터치패드·키보드). 섹션 헤더 스티키 |
| 키보드 | Tab 순회, ESC 닫기, Ctrl+C 선택 복사, ←/→ 같은 분류의 이전/다음 천체 |
| 외부 링크 | Host 경유(허용 목록 검증). 버튼에 도메인 표시 |
| 복사 | "텍스트로 복사" → 현재 텔레메트리 스냅샷을 평문으로 클립보드에 |

## 7.3 보조 인터랙션: 트레이와 설정

### 7.3.1 시스템 트레이 메뉴

**구현(1.0.6)**: 설정, 시점 조절 모드, 시점 초기화, 현재 시각으로 돌아가기(시뮬레이션 중일 때만), 쉬기, 바탕화면에 다시 붙이기, 범위·거리·각도·모니터, 마우스로 천체 고르기, 기록 폴더 열기, 끝내기가 있다. 아래의 게임 모드, 데이터 지금 갱신, 진단 정보 복사는 만들지 않았다.

```
 Orcus SolarSystem WallpaperMachine  ─ 실시간 · JPL Horizons 캐시(2026-12-26 갱신)     ← 상태 줄(비활성 항목)
 ───────────────────────────────────────────────
 ⏸ 일시정지 / ▶ 재개
 뷰 프리셋            ▸  내태양계 │ ● 8행성 표준 │ Kuiper+ │ 심우주
 시점                 ▸  ● 탑다운 │ 틸트
 ✓ 상호작용(호버/클릭)
   게임 모드: 상호작용 끄기
 ───────────────────────────────────────────────
 타임 머신…
 지금으로 복귀                                    ← 시뮬레이션 중일 때만 활성
 데이터 지금 갱신
 ───────────────────────────────────────────────
 설정…
 바탕화면 복구(레이어 다시 연결)
 로그 폴더 열기 │ 진단 정보 복사
 정보
 종료
```

- 좌클릭/더블클릭 → 설정 창. 툴팁 = 상태 줄 요약. Explorer 재시작 시 아이콘 재등록.
- 메뉴는 네이티브 팝업 메뉴(`TrackPopupMenuEx`). WebView를 띄우지 않아 즉시 열린다.

### 7.3.2 설정 창 (독립 창 + WebView, 닫으면 폐기)

**구현(1.0.6)**: 탭은 보기, 표시, 시간, 조작, 성능·전력, 일반, 정보의 7개로 줄였고 데이터와 접근성 항목은 일반 탭에 넣었다. 조작 탭에는 시점 조절 모드, 고정한 채로 확대·이동, 단축키를 더했다(§4.7.5). 아래 표에서 `render.theme`, `render.quality`, `render.ambient`, `layout.centerOffset`, `interaction.iconGuard`, `panel.mode`, 천체별 표시 목록, 갱신 현황과 "지금 갱신"·"캐시 비우기", 카탈로그 탭, 진단 정보 복사는 설정 창에 없다.

| 탭 | 항목(설정 키) | 기본값 |
|---|---|---|
| 일반 | 언어 `general.language`(auto/ko/en), Windows 시작 시 자동 실행 `general.autostart` | auto, 설치 시 선택 |
| 보기 | 뷰 프리셋 `view.preset`, 시점 `view.mode`, 틸트 고도 `view.tiltElevationDeg`, 스케일 법칙 `view.scaleLaw`, 행성 크기 `view.bodySize`, 테마 `render.theme`, 밝기 `render.brightness`(40~100%), **아이콘 가독성 딤** `render.iconDim`(아이콘 띠 뒤 배경을 0~60% 어둡게), 중심 오프셋 `layout.centerOffset`, 배치 크기 `layout.scale`, 대상 모니터 `layout.monitors` | planets8, topdown, 30°, linear, 100, deepSpace, 85%, 25%, (0,0), 1.0, primary |
| 천체·레이어 | 왜소행성 `layers.dwarfPlanets`, 후보 `layers.candidates`, 소행성대 `layers.asteroidBelt`, 카이퍼 벨트 `layers.kuiperBelt`, 궤도선 `layers.orbits`, 라벨 `layers.labels`, 위성 `layers.moons`(off/selected/always), 격자 `layers.grid`, HUD `layers.hud`, 천체별 표시 체크리스트 | on, on, on, on, on, auto, selected, off, on |
| 상호작용 | 사용 `interaction.enabled`, 호버 지연 `interaction.hoverDelayMs`, 바탕화면 활성 시에만 호버 `interaction.hoverRequiresDesktopForeground`, 수정자 키 `interaction.modifierKey`(none/alt/ctrl), 아이콘 가드 전략 `interaction.iconGuard`, 패널 형태 `panel.mode` | on, 90, off, none, folderView, card |
| 시간 | 표시 시간대 `display.timeZone`(auto/KST/UTC/목록), 24시간제 `display.clockFormat`, 초 표시 `display.showSeconds`, **타임 머신**(§7.3.3), 창 닫을 때 현재로 복귀 `time.simAutoReturn` | auto, 24h, off, on |
| 성능·전원 | FPS 상한 `render.fpsCap`(30/60/주사율), 품질 `render.quality`, 앰비언트 모션 `render.ambient`(off/low), 전체화면 시 중지 `policy.fullscreenSuspend`, 딥슬립 `policy.deepSleepMinutes`, 배터리 FPS `policy.batteryFpsCap` | 60, auto, off, on, 5, 30 |
| 데이터 | 온라인 갱신 `data.fetchEnabled`, 종량제 연결에서 갱신 `data.meteredFetch`, 마지막 갱신·소스 현황 표, "지금 갱신", "캐시 비우기" | on, off |
| 접근성 | 텍스트 배율 `a11y.textScale`(90~150%), 고대비 `a11y.highContrast`(auto/on/off), 색맹 친화 팔레트 `render.palette`, 모션 줄이기 `a11y.reducedMotion`(auto/on/off) | 100%, auto, default, auto |
| 카탈로그 | 사용자 카탈로그 폴더 열기, 파일별 검증 결과, 다시 읽기 | — |
| 정보 | 버전, 라이선스, 데이터 출처(NASA/JPL), 진단 정보 복사 | — |

설정 변경은 `ui.settings.patch` → Host 검증·저장 → `host.settings.sync`로 전 WebView에 전파. 300ms 내 화면 반영.

### 7.3.3 타임 머신(시간 시뮬레이터)

**구현(1.0.6)**: ±1시간 스텝, J2000.0 바로가기, 사용자 북마크를 뺀 나머지를 만들었다.

| 요소 | 사양 |
|---|---|
| 범위 | 1900-01-01 ~ 2100-12-31(시드 범위). 경계에서 재생 자동 정지 |
| 날짜·시각 입력 | 직접 입력 + 달력, 표시 시간대 기준(KST/UTC 전환) |
| 굵은 슬라이더 | 연 단위(1900~2100) |
| 미세 슬라이더 | 기준일 ±365일(일 단위), 스프링 복귀형 조그 휠 옵션 |
| 스텝 버튼 | ±1시간, ±1일, ±1개월, ±1년 |
| 재생 | ◀◀ / ▶▶ 방향, 속도: 실시간(1×), 1분/초, 1시간/초, 1일/초, 1주/초, 1개월/초, 1년/초. 일시정지 |
| 바로가기 | "지금", J2000.0, 사용자 북마크(최대 10) |
| 표시 | HUD에 **SIM** 배지 + 시뮬레이션 날짜(강조색). 실시간이 아님을 항상 명시 |
| 복귀 | "지금" 버튼, 트레이 "지금으로 복귀". `time.simAutoReturn`이 켜져 있으면 설정 창을 닫을 때 실시간으로 복귀("시뮬레이션 유지" 체크 시 예외) |
| 성능 | 재생·드래그 중 `Interactive_TimeScrub` 상태(60FPS). 멈추면 300ms 후 온디맨드 |
| 데이터 | §5.9: ±2년 창 즉시 → 전 구간 백그라운드 적재. 적재 전 구간으로 점프하면 케플러 생성 샘플로 즉시 그리고 도착 시 블렌드 |

## 7.4 작업 표시줄·아이콘 회피 (Safe Zone)

### 7.4.1 감지

| 대상 | 방법 |
|---|---|
| 모니터별 작업 영역 | `GetMonitorInfo().rcWork`(= 모니터별 `SPI_GETWORKAREA` 상당). 서드파티 도크 등 모든 앱바가 반영됨 |
| 주 작업 표시줄 | `SHAppBarMessage(ABM_GETTASKBARPOS)` → 사각형·가장자리(상/하/좌/우) |
| 보조 모니터 작업 표시줄 | `EnumWindows`에서 클래스 `Shell_SecondaryTrayWnd`의 `GetWindowRect` |
| 자동 숨김 | `SHAppBarMessage(ABM_GETSTATE) & ABS_AUTOHIDE`. 숨김 상태에서는 rcWork가 모니터 전체가 되므로 **피크 영역을 직접 예약** |
| 변경 알림 | `WM_SETTINGCHANGE(SPI_SETWORKAREA)`, `ABN_POSCHANGED`, `ABN_STATECHANGE`, `WM_DISPLAYCHANGE` |
| 아이콘 | Icon Guard의 점유 맵(§4.6) |

Windows 11 기본 UI는 하단만 제공하지만, 레지스트리·서드파티 도구로 상/좌/우에 둔 환경도 사각형 기반이라 같은 코드로 처리된다(T-OS-19).

### 7.4.2 계산

```text
function ComputeLayout(monitor, taskbar, iconMap, s /*settings*/) -> Layout
    safe ← monitor.rcWork
    if taskbar.onThisMonitor and taskbar.autoHide:
        safe ← Shrink(safe, taskbar.edge, taskbar.thickness)       // 피크 영역: HUD·라벨·툴팁 금지. 배경은 모니터 전체에 그림
    safe ← Deflate(safe, 24px × scale)

    bands ← []
    if s.iconAvoidance == "bands":
        for edge in [left, right, top]:
            band ← 그 가장자리에서 연속된 아이콘 열/행 묶음
            if band.count ≥ 3 and band.thickness ≤ 0.35 × Extent(safe, edge):
                safe ← Shrink(safe, edge, band.thickness + 12px × scale); bands.add(band)
    // 띠에 속하지 않는 흩어진 아이콘은 배치에는 반영하지 않고 라벨·툴팁 회피에만 사용

    (center, R_max) ← §6.2
    hudCorner ← 아이콘 띠·작업 표시줄에서 가장 먼 모서리(기본 우상단)
    return Layout { safe, center, R_max, bands, hudCorner, iconRects }
```

- 예: 왼쪽에 아이콘 2열(약 228px)이 있으면 Safe Zone이 오른쪽으로 줄고 태양계 중심도 오른쪽으로 이동한다.
- `layout.iconAvoidance = off`면 화면 중앙 고정. `layout.centerOffset`은 자동 결과에 더해지는 수동 보정.
- **아이콘 가독성 딤**: 아이콘 띠 영역 뒤 배경에 부드러운 어둠 그라데이션(`render.iconDim`)을 깔아 아이콘 라벨 대비를 확보. RT-A에 포함.
- Safe Zone이 너무 작아 R_max < 160px이면 축소 대신 회피를 포기하고 화면 중앙에 배치(천체가 아이콘 밑으로 들어가는 것을 허용).

## 7.5 접근성·가독성

| 항목 | 사양 |
|---|---|
| 명암 대비 | 모든 텍스트 4.5:1 이상. 씬 위 텍스트(라벨·HUD·툴팁)는 반투명 판 + 1px 텍스트 그림자로 배경과 무관하게 보장. 빌드 시 토큰 조합 자동 검사(T-UI-006) |
| 고대비 | `SPI_GETHIGHCONTRAST` 또는 `forced-colors` 감지 → 고대비 테마: 순흑 배경, 궤도 순백/노랑, 글로우·성운 제거, 선 굵기 +0.5px |
| 색맹 친화 팔레트 | `render.palette = colorblind`: Okabe–Ito 계열(`#E69F00`, `#56B4E9`, `#009E73`, `#F0E442`, `#0072B2`, `#D55E00`, `#CC79A7`, 흰색). **색에만 의존하지 않음**: 분류는 선 패턴(실선/파선/점선)과 마커 형태(링 실선/점선)로도 구분 |
| 텍스트 스케일 | `a11y.textScale` × Windows "텍스트 크기"(`HKCU\Software\Microsoft\Accessibility\TextScaleFactor`). CSS 변수 `--text-scale`로 라벨·툴팁·패널 일괄 적용. 패널은 150%에서도 가로 스크롤 없음 |
| 최소 글자 크기 | 라벨 12px, 본문 13px, 보조 11.5px(논리, 배율 적용 전) |
| 모션 줄이기 | `SPI_GETCLIENTAREAANIMATION` 꺼짐 또는 `prefers-reduced-motion` → 전환 0ms, 앰비언트 강제 off |
| 키보드·스크린 리더 | 패널·설정은 실제 창이므로 전 기능 키보드 조작, ARIA 레이블, 포커스 표시. 레이어(바탕화면)는 키보드 접근 대상이 아니며, 같은 정보는 **트레이 → 설정 → 천체 목록**에서 키보드로 열 수 있다 |
| 폰트 폴백 | `"Pretendard Variable", Pretendard, "Segoe UI Variable Text", "Segoe UI", "Malgun Gothic", system-ui, sans-serif`. 숫자는 `font-variant-numeric: tabular-nums`(1Hz 갱신 시 흔들림 방지) |
| 단위·숫자 | `Intl.NumberFormat(locale)`. 국문은 큰 수에 만·억 병기 옵션 |

## 7.6 국제화(i18n)

- UI 문자열: `src/ui/src/shared/i18n/{ko,en}.json`, 평면 키(`panel.telemetry.sunDistance`), `{name}` 치환. 누락 키는 영어 → 키 이름 순으로 폴백하고 개발 빌드에서 경고.
- 천체 이름·설명·배지: 카탈로그의 `name.ko/en`, `i18n.ko/en` 블록.
- 언어 결정: `general.language = auto` → `GetUserDefaultUILanguage()`가 한국어면 `ko`, 그 외 `en`.
- 날짜·시간·수: `Intl.*`. 별자리명은 국문(예: 육분의자리)·라틴명 병기.
- 검증: 두 언어 키 집합 동일성, 치환자 일치, 최장 문자열 레이아웃 스냅샷(T-UI-003).
- Host 문자열(트레이 메뉴·알림)은 같은 JSON을 빌드 시 리소스로 임베드해 재사용.

## 7.7 디자인 토큰(요약)

| 토큰 | 값 | 용도 |
|---|---|---|
| `--bg-base` | `#05060A` | 레이어 기준색 |
| `--surface` | `rgba(16,18,26,0.72)` + 시스템 아크릴 | 패널 |
| `--text-1 / --text-2` | `#E8ECF4` / `#A9B2C3` | 본문 / 보조 |
| `--accent` | `#7FB7FF` | 선택·링·SIM 배지 |
| `--warn` | `#FFC46B` | 근사·오프라인 배지 |
| 궤도색(기본) | 수성 `#B5A79B`, 금성 `#E3C58F`, 지구 `#5B9BE6`, 화성 `#D1603D`, 목성 `#D9A46E`, 토성 `#E6CF8C`, 천왕성 `#8FD6DD`, 해왕성 `#4F78E0`, 왜소행성 `#C9A7F5`, 후보 `#8FE3B0`, 위성 `#C7CDD8`, 탐사선 `#F5F58A` | 카탈로그 `color`가 우선 |
| 반경·간격 | 모서리 12px(패널) / 8px(툴팁·칩), 간격 단위 4px | |

---

# 8. 성능·전력·보안 예산 및 최적화 전략

## 8.1 목표 예산표

기준 환경: i5-7500(4코어) / 16GB / GTX 1050 / 1920×1080 60Hz / Windows 11 25H2. 모든 값은 **목표(Target)**이며 Phase 0에서 가능성을 확인하고 Phase 6에서 실측으로 합격 판정한다. CPU%는 작업 관리자 기준(전 코어 합 100%), 메모리는 Host + Guardian + 모든 `msedgewebview2.exe`의 Private Working Set 합.

| 항목 | 유휴 `DesktopVisible_Idle` | 호버 `DesktopVisible_Hover` | 타임 스크럽 `Interactive_TimeScrub` | 가림/전체화면 | 측정 |
|---|---|---|---|---|---|
| CPU | ≤ 0.3% (10분 평균) | ≤ 4% | ≤ 10% | ≤ 0.05% | T-PERF-001/002, WPA CPU Usage |
| GPU(3D 엔진) | ≤ 1% | ≤ 12% | ≤ 25% | 0% | `typeperf "\GPU Engine(*)\Utilization Percentage"` |
| RAM 합계 | ≤ 320MB | ≤ 330MB | ≤ 360MB (시드 전 구간 적재 포함) | ≤ 260MB → 딥슬립 ≤ 70MB | T-PERF-003 |
| ├ Host | ≤ 60MB | | | | |
| ├ Guardian | ≤ 5MB | | | | |
| └ WebView2(브라우저+GPU+레이어 렌더러+유틸리티) | ≤ 255MB | | | | |
| 패널 열림 / 설정 열림 추가분 | +80MB / +80MB | | | | |
| VRAM(전용, WebView2 기본 비용 포함) | ≤ 320MB @1080p | ≤ 384MB @1080p | ≤ 384MB @1080p | GPU 해제 후 ≤ 30MB | `\GPU Process Memory(*)\Dedicated Usage` |
| 디스크 쓰기 | 99% 이상의 분(minute)에서 0바이트 | 0 | 0 | 0 | Process Monitor |
| 로그 | ≤ 1MB/일(Information 수준) | | | | |
| DB 쓰기 | 통상 일 1회 배치(≤ 300KB) | | | | |
| 네트워크 | 통상 일 0~5건, 1회전 19건, 상한 200건/일, ≤ 1.5MB/일 | | | | `fetch_audit_log` |
| Host 타이머 깨어남 | ≤ 1회/s | | | 0 | WPA |
| 스레드 / GDI / USER 핸들(Host) | ≤ 25 / ≤ 50 / ≤ 60(실측 45~47. 처음 목표는 30), 24시간 증가 0 | | | | T-PERF-005 |

| 지연 예산 | 목표 |
|---|---|
| 콜드 스타트(프로세스 시작 → 첫 프레임) | ≤ 2.5s (부팅 직후 콜드) / ≤ 1.2s (웜) |
| └ 내역(Est.) | Host 초기화 250ms · DB 열기+카탈로그 해시 확인 80ms · 데스크톱 탐지·바인딩 150ms · WebView2 환경+컨트롤러 600~1,200ms · UI 로드+첫 렌더 300ms |
| 입력 콜백(T-Input) | p99 ≤ 20µs(Raw Input) / ≤ 50µs(LL 훅), 최악 ≤ 5ms |
| 게이팅+히트테스트(T-InputWorker) | 통상 ≤ 10µs, G1 조기 기각 ≤ 0.2µs |
| 호버 → 하이라이트 | p95 ≤ 50ms |
| 호버 → 툴팁 가시 | p95 ≤ 250ms(체류 90ms + 페이드 포함) |
| 클릭 → 패널 첫 페인트 | p95 ≤ 150ms(웜) / ≤ 600ms(콜드) |
| 설정 변경 → 화면 반영 | ≤ 300ms |
| Explorer 재시작 → 복구 | ≤ 5s |
| 전체화면 진입 → 렌더 정지 / 입력 해제 | ≤ 1s / ≤ 250ms |

배포·저장 예산: 설치 크기 ≤ 150MB(v0.1.0, self-contained 런타임 포함, 시드 제외. 실측 141MB. 처음 목표는 120MB였으나 UI Automation이 WPF 파일 일부를 부른다. v0.2에서 `IUIAutomation`을 직접 불러 줄이는 방법은 [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md#크기-목표)에 있다), 사용자 데이터 ≤ 150MB(`cache.db` ≤ 50MB, WebView2 사용자 데이터 폴더 ≤ 60MB, 로그 ≤ 10MB), 덤프는 별도 상한 200MB.

## 8.2 상태별 동적 FPS 정책

M-POLICY가 상태를 판정해 `host.policy.state { state, fpsCap, allowAmbient, interaction }`로 UI에 내려 준다. UI는 `fpsCap`을 넘지 않는다.

| 상태 | 진입 조건 | 씬 FPS | HUD | 입력 감지 | WebView | 네트워크 갱신 |
|---|---|---|---|---|---|---|
| `DesktopVisible_Idle` | 바탕화면 가시 면적 ≥ 2%, 최근 2초 상호작용 없음 | **이벤트 구동**(60초 틱 1프레임). 앰비언트 `low`면 5FPS | 1Hz 텍스트 | 켬 | 가시 | 허용 |
| `DesktopVisible_Hover` | 호버·선택·전환 애니메이션 진행 중 | 애니메이션 동안만 상한 60(설정 30/60/주사율), 종료 300ms 후 Idle | 1Hz | 켬 | Normal | 허용 |
| `Interactive_TimeScrub` | 타임 머신 재생·드래그, 프리셋/뷰 전환 | **60**(= min(설정 상한, 주사율)) | 프레임마다 | 켬 | Normal | 보류 |
| `Occluded` | 레이어가 있는 모든 모니터에서 바탕화면 가시 면적 < 2%가 2초 지속 | **0** | 정지 | **등록 해제**(가시 복귀 이벤트로 재등록) | 가시 유지(재노출 시 깜박임 방지) | 허용 |
| `Fullscreen` | §4.10.2의 S1∨S2∨S3 | **0** | 정지 | **즉시 해제** | 10초 후 GPU 해제+일시 중단, 5분 후 딥슬립 | **보류** |
| `OnBattery` | DC 전원 | 상한 30, 앰비언트 off | 1Hz | 켬 | Normal | 허용 |
| `BatterySaver` | 절전 모드 켜짐 또는 배터리 < 20%(DC) | 이벤트 구동만, 전환 애니메이션 0ms | 1분 | 켬 | Low | 보류(데이터가 30일 이상 낡았을 때만) |
| `DisplayOff` | 콘솔 디스플레이 꺼짐 | **0** | 정지 | 해제 | 30초 후 일시 중단 | 허용 |
| `SessionLocked` | 잠금 화면 | **0** | 정지 | 해제 | 30초 후 일시 중단 | 허용 |
| `RemoteSession` | RDP 연결 | **0**(마지막 프레임 유지) | 정지 | 해제 | 일시 중단 | 허용 |
| `Suspended` | 시스템 절전 진입 | 0 | — | 해제 | — | 취소 |
| `UserPaused` | 트레이 일시정지 | 0(마지막 프레임 유지) | 정지 | 해제 | 일시 중단 | 보류 |

**구현(1.0.5)**: `Fullscreen`, `DisplayOff`, `SessionLocked`, `RemoteSession`, `Suspended`, `UserPaused`가 동작하며, 표의 지연 시간 없이 바로 입력을 해제하고 화면을 일시 중단한다. 1.0.6에서 배터리(`policy.batteryFpsCap`, 기본 30), 절전 모드(15FPS), 딥슬립을 더했다. `Occluded`는 만들지 않아, 다른 창이 바탕화면을 모두 가려도 1분에 한 번씩 그린다.

우선순위(동시 성립 시 위가 이김): `Suspended > SessionLocked > DisplayOff > Fullscreen > UserPaused > Occluded > RemoteSession > BatterySaver > OnBattery > TimeScrub > Hover > Idle`.

**가림 계산**(`OcclusionCalculator`):

```text
입력: 레이어가 있는 모니터 m
region ← Rect(m.rcWork)
for w in EnumWindows (Z-order 위→아래):
    if !IsWindowVisible(w) or IsIconic(w) or IsCloaked(w): continue        // DWMWA_CLOAKED
    if root(w) is desktop/shell (Progman, WorkerW, Shell_TrayWnd…) or 우리 창: continue
    if exstyle(w) has WS_EX_LAYERED|WS_EX_TRANSPARENT (클릭 통과 오버레이) : continue
    if area(rect(w)) < 4% of m: continue                                    // 작은 창은 무시(비용 절감)
    region ← region − rect(w)                                               // CombineRgn(RGN_DIFF)
visibleFraction ← area(region) / area(m.rcWork)
```

재계산 트리거: `EVENT_SYSTEM_FOREGROUND`, `MOVESIZEEND`, `MINIMIZESTART/END`, top-level `SHOW/HIDE/CLOAKED/UNCLOAKED`(250ms 디바운스) + 가시 상태에서 5초 안전 폴링. 비용 Est. 50~200µs.

**앰비언트 모션**(`render.ambient`): `off`(기본) = 완전 정지 화면. `low` = 태양 코로나 맥동 + 별 약 50개 반짝임을 5FPS로(L3에만 그리므로 RT 재생성 없음). 배터리·RDP·모션 줄이기에서는 강제 off.

## 8.3 WebView2 메모리·캐시·텍스처 제어

| 수단 | 적용 |
|---|---|
| 프로세스 공유 | 모든 WebView가 하나의 사용자 데이터 폴더·동일 옵션 → 브라우저/GPU/유틸리티 프로세스 공유 |
| 지연 생성 | 패널: 기동 10초 후 유휴 시 사전 생성 → 즉시 일시 중단. 설정: 열 때 생성, 닫으면 컨트롤러 `Close()` |
| `MemoryUsageTargetLevel` | **사용하지 않음**(1.0.5). `TrySuspendAsync`와 함께 쓰지 않는다. 일시 중단한 화면의 메모리는 브라우저가 스스로 줄인다. 시험이 코드에 이 속성이 없는지 확인한다 |
| `TrySuspendAsync` | 닫은 패널과 §8.2의 쉬는 상태 전부. 먼저 `IsVisible = false`로 숨겨야 하고, 메시지를 보내기 전 반드시 `Resume()` |
| 처음 보이는 상태 | 숨은 창 안에서 만든 WebView는 숨은 채로 시작하고 창을 보여도 바뀌지 않는다(실측). 만든 직후 `IsVisible`을 껐다 켠다 |
| GPU 해제 | `host.lifecycle { phase: "releaseGpu" }` → UI가 RT·텍스처·지오메트리 dispose + `WEBGL_lose_context.loseContext()` → 게임에 VRAM 반환(GTX 1050 2GB 환경에서 중요) |
| 딥슬립 | 전체화면 5분 지속(1.0.6: 쉬는 이유와 관계없이 `policy.deepSleepMinutes`가 지나면. 설정 창이 열려 있으면 하지 않음) → 모든 컨트롤러 폐기(브라우저 프로세스 종료). 레이어 창은 마지막 프레임 스냅샷 비트맵(1080p 약 8MB)을 GDI로 표시. 복귀 시 재생성(Est. 1~2초) |
| JS 힙 | 레이어 ≤ 48MB. 프레임 루프 내 할당 금지(사전 할당 `Float32Array`/`Float64Array`, 객체 풀). 타임 머신 전 구간 데이터(약 11.5MB)는 실시간 복귀 10분 후 해제 |
| 웹 저장소 | **사용하지 않음**(localStorage·IndexedDB·쿠키·서비스 워커 없음, INV-3). 따라서 사용자 데이터 폴더에는 HTTP/코드/GPU 셰이더 캐시만 생긴다 |
| 디스크 캐시 | 브라우저 인자 `--disk-cache-size=10485760` `[V-15]`. 앱 버전이 바뀌면 `Profile.ClearBrowsingDataAsync(DiskCache)`. 기동 시 사용자 데이터 폴더가 60MB를 넘으면 캐시 정리 |
| 텍스처 | 행성 아틀라스 1장(High/Medium 2048², Low 1024², 밉맵 포함 약 22MB/5.5MB), 고리·스프라이트 시트 512². 텍스처 총량 ≤ 32MB. 소스는 WebP → `createImageBitmap`. **GPU에 올린 직후 `ImageBitmap.close()`로 디코딩 버퍼를 버리고** `<img>`의 `src`도 비운다(2K 지도 한 장의 디코딩 크기 8MB). 사용자 텍스처는 ≤ 2048², 합계 ≤ 16MB |
| 렌더 타깃 | RT-A·RT-B 각 RGBA8 렌더 해상도(1080p에서 각 8.3MB). 4K Low에서는 0.75배 |
| 렌더러 크래시 | `ProcessFailed` → 종류별 처리: 렌더러 종료 = 재로드, GPU 프로세스 종료 = 자동 복구 대기 후 전체 dirty, 브라우저 프로세스 종료 = 환경·컨트롤러 재생성. 5분 내 3회 반복 시 정적 폴백 화면 + 트레이 알림 |
| 런타임 업데이트 | `NewBrowserVersionAvailable` → 다음 유휴·가림 시점에 환경 재생성 |

## 8.4 IPC 직렬화 최소화

| 원칙 | 구현 |
|---|---|
| 포인터 원시 이벤트를 보내지 않는다 | 호버/클릭은 **상태 전이 시에만** 의미 이벤트 1건. 빈 바탕화면 위 이동 = IPC 0건 |
| 프레임당 IPC 0건 | 위치·텔레메트리는 UI가 로컬 계산(ADR-007). 타임 머신 **재생** 중에는 각 WebView가 배속으로 스스로 진행하므로 IPC 없음. 슬라이더 **드래그** 중에만 설정 창 → Host → 레이어로 `host.time.sync`를 ≤ 30Hz(200바이트 미만) 중계 |
| 대용량은 한 번만 | 천체력 세그먼트는 하루 1회, base64 Float64(JSON 숫자 배열 대비 약 1/3 크기·파싱 비용) |
| 변경분만 | 설정·카탈로그는 해시가 바뀔 때만 전체 재전송, 설정 변경은 패치 |
| 스로틀 | `ui.hitRegions.sync`: 1px 이상 변할 때만, 스크럽 중 ≤ 10Hz. `ui.perf.report`: 10초 1회(디버그 수준에서만) |
| 크기 제한 | UI→Host ≤ 256KB, Host→UI ≤ 1MB(세그먼트는 512KB 청크) |
| 직렬화기 | `System.Text.Json` 소스 생성(`IpcJsonContext`), 리플렉션 없음, `ArrayBufferWriter` 풀링, UTF-8 |
| 예산 | 유휴 ≤ 1건/분(시간 보정), 호버 ≤ 10건/s, 타임 머신 재생 ≤ 10건/s(히트 영역), 슬라이더 드래그 ≤ 40건/s(시간 동기 30 + 히트 영역 10) |
| 향후 | 프로파일에서 base64가 병목이면 `PostSharedBufferToScript`(공유 버퍼)로 교체(v1.1) |

## 8.5 보안 설계

### 8.5.1 위협 모델

| 위협 | 경로 | 대응 |
|---|---|---|
| 변조된 Horizons 응답(중간자·서버 침해)으로 XSS·파서 공격 | 네트워크 | TLS 체인 검증(우회 금지), 응답 크기 제한, **화이트리스트 파싱**(검증된 헤더 줄과 숫자만 추출), 응답 텍스트를 UI에 전달하지 않음 |
| 악성 사용자 카탈로그(공유받은 플러그인 JSON) | 로컬 파일 | JSON Schema, 길이·문자 제한, 링크 스킴·도메인 제한, 텍스처 경로·형식·크기 제한, UI는 텍스트 노드로만 렌더 |
| WebView 탈취(임의 네비게이션, 외부 스크립트 로드) | WebView | CSP, 네비게이션·새 창 차단, 앱 오리진 외 리소스 요청 전면 거부, Host Object 없음 |
| 침해된 렌더러가 IPC로 Host 악용 | WebMessage | 오리진 검사, 스키마 검증, 크기·빈도 제한, 명령 허용 목록. **Host는 IPC로 파일 경로·임의 URL·실행 명령을 받지 않는다** |
| 로컬 권한 상승 | 설치·실행 | `asInvoker`, per-user 설치, HKLM·서비스·드라이버 없음, 제어 파이프 ACL = 현재 사용자 SID |
| DLL 검색 순서 하이재킹 | 로딩 | 기동 직후 `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32 \| LOAD_LIBRARY_SEARCH_APPLICATION_DIR)`. 릴리스는 코드 서명 + SHA-256 공개 |
| 공급망 | NuGet·npm | lockfile, `dotnet restore --locked-mode`, `npm ci`, 취약점 감사(`dotnet list package --vulnerable`, `npm audit`), 의존성 최소화 |
| 개인정보 유출 | 로그·네트워크 | 원격 측정 없음, User-Agent에 식별자 없음, 로그 스크러빙(§8.5.6) |

### 8.5.2 WebView2 설정

| 설정 | 값 |
|---|---|
| `AreDevToolsEnabled` | Release: false (Debug 빌드만 true) |
| `AreDefaultContextMenusEnabled` | false |
| `AreBrowserAcceleratorKeysEnabled` | false (F5, Ctrl+P 등 차단) |
| `IsStatusBarEnabled` / `IsZoomControlEnabled` / `IsPinchZoomEnabled` / `IsSwipeNavigationEnabled` | false |
| `IsGeneralAutofillEnabled` / `IsPasswordAutosaveEnabled` | false |
| `AreHostObjectsAllowed` | **false** |
| `IsWebMessageEnabled` / `IsScriptEnabled` | true |
| `IsBuiltInErrorPageEnabled` | false |
| `IsReputationCheckingRequired` | false (로컬 콘텐츠만 로드) |
| 환경 옵션 | `AreBrowserExtensionsEnabled = false`, `IsCustomCrashReportingEnabled = true`(크래시 덤프를 외부로 보내지 않음), 원격 디버깅 포트 없음 |
| 권한 요청(`PermissionRequested`) | 전부 거부(카메라·마이크·위치·알림·클립보드 읽기) |
| 다운로드(`DownloadStarting`) | 전부 취소 |

### 8.5.3 콘텐츠 오리진과 CSP

- **`file://` 금지.** UI는 가상 호스트 매핑으로만 로드: `SetVirtualHostNameToFolderMapping("app.orcussolarsystemwallpapermachine.example", "<설치>\ui", CoreWebView2HostResourceAccessKind.Deny)`. 예약 TLD `.example` 사용. 첫 로드 지연이 관측되면 `WebResourceRequested` 직접 서빙으로 전환 `[V-15]`.
- 사용자 텍스처: `user.orcussolarsystemwallpapermachine.example` → `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\catalog.d\textures`(Host가 매직 바이트·크기 검증을 통과시킨 파일만 카탈로그에 노출).

```html
<meta http-equiv="Content-Security-Policy" content="
  default-src 'none';
  script-src 'self';
  style-src 'self';
  img-src 'self' https://user.orcussolarsystemwallpapermachine.example data: blob:;
  font-src 'self';
  connect-src 'none';
  worker-src 'self';
  media-src 'none'; object-src 'none'; frame-src 'none'; child-src 'none';
  base-uri 'none'; form-action 'none';
  require-trusted-types-for 'script'; trusted-types 'none'">
```

- `connect-src 'none'`: 페이지는 네트워크에 접근하지 못한다. 모든 외부 통신은 Host의 `HttpClient`.
- `trusted-types 'none'`: 문자열을 HTML로 해석하는 싱크(`innerHTML`, `insertAdjacentHTML`, `document.write`) 사용 자체가 런타임 오류가 된다. 코드 규칙으로도 금지: DOM은 Preact JSX(자동 이스케이프) 또는 `textContent`로만 만들고, `dangerouslySetInnerHTML`·`eval`·`new Function`은 ESLint로 차단.
- 인라인 스크립트·스타일 없음(Vite 빌드 산출물은 외부 파일만). 동적 스타일은 CSSOM(`element.style`)으로.

다층 방어(Host 측):

```text
NavigationStarting   : uri가 https://app.orcussolarsystemwallpapermachine.example/ 로 시작하지 않으면 Cancel
NewWindowRequested   : 항상 Handled = true (새 창 금지)
WebResourceRequested : 필터 "*" 등록 → 허용 오리진 외 요청은 403 응답으로 대체
WebMessageReceived   : args.Source 오리진 검사 → 봉투·스키마 검증 → 라우팅
FrameNavigationStarting : 항상 Cancel (iframe 금지)
```

### 8.5.4 외부 링크

`ui.command { name: "openExternal", linkId }` — UI는 **URL이 아니라 카탈로그의 링크 ID**를 보낸다. Host가 카탈로그에서 URL을 조회해 검증 후 연다. 1.0.6에서 구현했고, 사용자가 도메인을 더하는 설정은 없다.

| 검증 | 규칙 |
|---|---|
| 스킴 | `https`만 |
| 호스트 | `catalog/link_allowlist.json` 접미사 일치: `nasa.gov`, `jpl.nasa.gov`, `esa.int`, `iau.org`, `minorplanetcenter.net`, `wikipedia.org`, `kasi.re.kr` + 사용자가 설정에서 추가한 도메인 |
| 형태 | 길이 ≤ 2,048, 사용자 정보(`user@`) 없음, 제어문자·공백 없음, IDN은 퓨니코드로 정규화 후 비교 |
| 실행 | `ShellExecuteEx("open", url)` — 기본 브라우저. 인자 결합 없음 |
| 빈도 | 초당 1회 |

### 8.5.5 최소 권한 실행

- 매니페스트 `requestedExecutionLevel level="asInvoker" uiAccess="false"`. 관리자 권한을 요구하는 기능 없음.
- 쓰기 위치: `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\`(데이터·로그·덤프), `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`(자동 시작)뿐.
- 수신 대기 소켓 없음. 프로세스 간 통신은 로컬 명명 파이프 `\\.\pipe\OrcusSolarSystemWallpaperMachine.Control.<SID 해시>`(현재 사용자 전용 ACL, 원격 접속 거부 `PIPE_REJECT_REMOTE_CLIENTS`).
- 방화벽 관점: 아웃바운드 HTTPS(443) → `ssd.jpl.nasa.gov`만. 차단되어도 기능 손실 없음(INV-4).
- 높은 무결성(관리자) 창 위의 입력은 OS가 전달하지 않는다 — 의도된 동작으로 받아들이고 우회하지 않는다.

### 8.5.6 로컬 파일·로그의 개인정보 배제

| 규칙 | 내용 |
|---|---|
| 경로 | 사용자 프로필 경로는 `%USERPROFILE%`·`%LOCALAPPDATA%` 토큰으로 치환 후 기록 |
| 창 정보 | 창 **제목은 절대 기록하지 않는다.** 클래스명도 바탕화면·셸 구성 창에 한해 기록. 타 앱은 "foreign" |
| 프로세스 | 전체화면 앱의 프로세스명·경로를 조회·기록하지 않는다(사유 코드 `S1/S2/S3`만) |
| 바탕화면 | 아이콘 이름·파일명 기록 금지. 개수와 띠 형태만 |
| 네트워크 | 요청 파라미터(천체 지정자·기간)는 기록, IP·프록시 자격 증명 등은 기록하지 않음 |
| 하드웨어 | GPU는 벤더 분류만, 모니터는 해상도·배율·개수만(EDID 시리얼은 메모리 내 해시로만 사용) |
| 덤프 | 1.0.6: 상주 프로그램의 메모리 덤프는 기본으로 만들지 않는다. 메모리에는 가릴 수 없는 경로와 이름이 들어 있기 때문이다. 처리하지 못한 예외는 가린 채로 로그에 남긴다(`app.crash`). 덤프가 꼭 필요하면 사용자가 환경 변수로 켠다([RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md#기록과-덤프)). 자동 전송은 없다 |
| 검사 | `PiiScrubber`가 모든 로그 문자열에 적용, T-SEC-004가 로그 파일에서 사용자명·프로필 경로 패턴을 탐지하면 실패 |

---

# 9. 저장소 디렉터리 구조, 데이터 스키마, IPC 계약 및 핵심 인터페이스

## 9.1 디렉터리 트리

**구현(1.0.6)**: 바탕화면 통합과 배포 부분의 실제 구성은 아래와 같고, 그 아래의 트리는 처음 계획이다.

| 폴더 | 내용 |
|---|---|
| `src/OrcusSolarSystemWallpaperMachine.Desktop` | 결합(`Binding`), 아이콘 지도(`Icons`), 배치(`Layout`), 입력(`Input`), 정책(`Policy`), 잠금 파일과 복원(`Guard`). 바탕화면과 전역 입력을 건드리는 코드는 모두 여기에 둔다 |
| `src/OrcusSolarSystemWallpaperMachine.App` | 상주 프로그램: 레이어 창과 패널 창, WebView2 수명, 트레이, 명령줄, 자체 점검 |
| `src/OrcusSolarSystemWallpaperMachine.Guardian` | 감시 프로그램 |
| `scripts` | `publish-portable.ps1`(배포본), `measure-app.ps1`(CPU·메모리·GPU·핸들), `measure-clicks.ps1`(실제 클릭 1,000회) |
| `scripts/portable` | 배포본에 넣는 사용 안내, 복구 스크립트, 제거 스크립트 |
| `src/OrcusSolarSystemWallpaperMachine.Host` | 읽기 전용 관찰과 진단, 상주 서비스 조립, 잠근 WebView2 설정(`UiWebView`) |

런타임 데이터 폴더의 화면 자료는 `webview2\desktop`, 마지막 화면은 `run\snapshot.png`다.
```
<저장소 루트>/
├─ OrcusSolarSystemWallpaperMachine.sln  전체 C# 프로젝트 솔루션
├─ global.json                           .NET SDK 10 버전 고정
├─ Directory.Build.props                 공통 빌드 속성(Nullable, 경고=오류, 결정적 빌드, 분석기)
├─ Directory.Packages.props              중앙 패키지 버전 관리(+ packages.lock.json)
├─ NuGet.config                          패키지 소스 고정
├─ .editorconfig / .gitattributes / .gitignore
├─ README.md                             빌드·실행·복구 요약
│
├─ docs/
│  ├─ IMPLEMENTATION_PLAN.md             본 문서
│  ├─ poc/                               Phase 0 실측 보고서(V-01~V-20 결과)
│  ├─ adr/                               본 문서 이후 추가되는 ADR
│  ├─ USER_GUIDE.md                      사용자 안내(Phase 6)
│  └─ TROUBLESHOOTING.md                 장애 대응 매뉴얼(Phase 6, §11.4 기반)
│
├─ contracts/
│  ├─ ipc/*.schema.json                  IPC 메시지 JSON Schema(계약의 원본)
│  ├─ catalog.schema.json                천체 카탈로그 JSON Schema
│  ├─ missions.schema.json               탐사 임무 JSON Schema
│  └─ settings.schema.json               설정 키·형·범위·기본값(Data에 내장, 코드에 기본값을 다시 적지 않음)
│
├─ catalog/
│  ├─ core.catalog.json                  코어 천체(태양·행성·왜소행성·후보·위성) 메타데이터
│  ├─ missions.json                      탐사 미션과 천체별 이벤트(UTC 날짜, 일자를 확정하지 못하면 YYYY-MM)
│  ├─ scale_presets.json                 스케일 프리셋 매듭표(§6.1.3)
│  ├─ constellations_b1875.json          IAU 별자리 경계(B1875) + 라틴명/국문명(국문은 출처를 확인한 것만)
│  ├─ leap_seconds.json                  ΔAT 표, ΔT 다항식 구간
│  ├─ link_allowlist.json                외부 링크 허용 도메인
│  └─ examples/voyager.plugin.json       사용자 플러그인 예시(보이저 1·2, 뉴호라이즌스)
│
├─ assets/
│  ├─ textures/                          atlas_2048.webp, atlas_1024.webp, saturn_ring.webp, sprites.webp, LICENSES.md
│  ├─ fonts/                             PretendardVariable.woff2, OFL.txt
│  └─ icons/                             app.ico, tray_normal.ico, tray_paused.ico, tray_warn.ico
│
├─ seed/                                 seed.db — CatalogBuilder 산출물(릴리스 아티팩트, 저장소에는 해시만)
│
├─ src/
│  ├─ OrcusSolarSystemWallpaperMachine.Core/
│  │  ├─ Result.cs                       예외 없는 성공/실패 결과 타입
│  │  │                                  (시계 추상화는 .NET의 TimeProvider를 쓴다: 벽시계·단조 시계·타이머를 함께 주입)
│  │  ├─ AppPaths.cs                     데이터·로그·덤프·포터블 경로 결정
│  │  ├─ AppOptions.cs                   CLI·환경 옵션 모델
│  │  ├─ Logging/LogSetup.cs             Serilog 구성(롤링, 크기 상한)
│  │  ├─ Logging/PiiScrubber.cs          로그 문자열 개인정보 제거
│  │  ├─ Events/EventBus.cs              프로세스 내 타입드 pub/sub
│  │  ├─ Threading/SpscRingBuffer.cs     단일 생산자/소비자 락프리 링 버퍼
│  │  ├─ Threading/StaThread.cs          메시지 펌프를 가진 STA 스레드 래퍼
│  │  ├─ Threading/Debouncer.cs          이벤트 디바운스/스로틀
│  │  └─ Geometry/RectI.cs, PointI.cs    정수 픽셀 기하
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Data/
│  │  ├─ SqliteConnectionFactory.cs      app/cache/seed ATTACH, PRAGMA 설정
│  │  ├─ Migrations/MigrationRunner.cs   전진 전용 마이그레이션 실행·백업
│  │  ├─ Migrations/app/0001_init.sql    app.db 초기 스키마
│  │  ├─ Migrations/cache/0001_init.sql  cache.db 초기 스키마
│  │  ├─ Repositories/BodyRepository.cs  천체·위성·미션 조회
│  │  ├─ Repositories/ElementsRepository.cs  궤도요소(사다리 포함) 조회
│  │  ├─ Repositories/SampleRepository.cs    샘플 upsert·구간 조회
│  │  ├─ Repositories/CoverageRepository.cs  커버리지·만료 관리
│  │  ├─ Repositories/SeedReader.cs      seed.db 세그먼트 BLOB 슬라이스
│  │  ├─ Repositories/FetchAuditRepository.cs  수신 감사 로그
│  │  ├─ Catalog/CatalogModels.cs        카탈로그 DTO
│  │  ├─ Catalog/CatalogLoader.cs        JSON 로드·스키마 버전 상향
│  │  ├─ Catalog/CatalogValidator.cs     스키마·범위·문자열 검증
│  │  ├─ Catalog/CatalogImporter.cs      JSON → app.db 임포트(해시 기반)
│  │  ├─ Settings/SettingsService.cs     설정 읽기/쓰기/검증/변경 이벤트
│  │  └─ Maintenance/RetentionJob.cs, DbRecovery.cs  보존 정책, 손상 복구
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Ephemeris/
│  │  ├─ Time/TimeScales.cs              UTC↔JD↔TT↔TDB 변환
│  │  ├─ Time/LeapSecondTable.cs, DeltaT.cs  윤초표, ΔT 근사
│  │  ├─ Time/ClockDiscontinuityMonitor.cs   시계 변경·불연속 감지
│  │  ├─ Time/SimClock.cs                실시간/시뮬레이션 시간원(기준점+배속)
│  │  ├─ Kepler/OrbitalElements.cs       요소 모델(접촉/평균+변화율)
│  │  ├─ Kepler/KeplerSolver.cs          케플러 방정식(타원·쌍곡선·보편 변수)
│  │  ├─ Kepler/KeplerPropagator.cs      IOrbitalPropagator 구현
│  │  ├─ Kepler/StandishPlanets.cs       JPL 근사 요소 8행성
│  │  ├─ Kepler/ElementLadder.cs         최근접 에포크 요소 선택
│  │  ├─ Kepler/SunBarycenter.cs         태양 SSB 오프셋(샘플 또는 근사)
│  │  ├─ Kepler/LowPrecisionMoon.cs      저정밀 달 이론(최종 폴백)
│  │  ├─ Moons/MoonPropagator.cs         모행성 중심 위성 전파·기준면 회전
│  │  ├─ Horizons/HorizonsRequestBuilder.cs  화이트리스트 파라미터 URL 생성
│  │  ├─ Horizons/HorizonsClient.cs      HTTP 호출·회복 탄력성 파이프라인
│  │  ├─ Horizons/HorizonsVectorParser.cs    VECTORS 응답 파싱·검증
│  │  ├─ Horizons/HorizonsElementsParser.cs  ELEMENTS 응답 파싱(도구용)
│  │  ├─ Horizons/HorizonsErrorClassifier.cs 오류 분류
│  │  ├─ Samples/SampleSegment.cs, GridMath.cs  세그먼트 모델, 격자 정렬
│  │  ├─ Samples/HermiteInterpolator.cs  3차 Hermite(진단·도구용)
│  │  ├─ Samples/SegmentEncoder.cs       Float64 LE → base64
│  │  ├─ EphemerisService.cs             IEphemerisProvider 구현(소스 선택)
│  │  ├─ RefreshScheduler.cs             TTL·창·우선순위 갱신 스케줄
│  │  └─ NetworkStatus.cs                연결·종량제 상태
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Desktop/
│  │  ├─ NativeMethods.txt               CsWin32 생성 대상 API 목록
│  │  ├─ Shell/DesktopProbe.cs           토폴로지 탐지(§3.2.2)
│  │  ├─ Shell/DesktopBinding.cs         탐지 결과 모델(Raised/Legacy/Unsplit)
│  │  ├─ Shell/ShellWatcher.cs           TaskbarCreated·Explorer 종료 감시
│  │  ├─ Layer/LayerWindow.cs            레이어 창 생성·스타일·삽입
│  │  ├─ Layer/DesktopLayerHost.cs       IDesktopLayerHost 구현
│  │  ├─ Layer/BindingStateMachine.cs    재바인딩 상태 머신(§3.4)
│  │  ├─ Layer/LayerHealthChecker.cs     H1~H7 검사·수리
│  │  ├─ Layer/PixelVerifier.cs          바인딩 픽셀 검증
│  │  ├─ Layer/DesktopRestorer.cs        배경 다시 그리기·복원(Guardian과 공유 소스)
│  │  ├─ Layer/LayerLockFile.cs          layer.lock 기록·낡은 잠금 판정
│  │  ├─ Layer/StaticSnapshotFallback.cs 정적 스냅샷 모드(옵트인)
│  │  ├─ Monitors/MonitorTopology.cs     모니터 열거·diff
│  │  ├─ Monitors/DpiHelper.cs           DPI 컨텍스트·변환
│  │  ├─ SafeZone/TaskbarProbe.cs        작업 표시줄 위치·자동 숨김
│  │  ├─ SafeZone/SafeZoneCalculator.cs  Safe Zone·중심·R_max 계산(§7.4)
│  │  ├─ Windows/Win32Window.cs          창 클래스·WndProc 기반 클래스
│  │  ├─ Windows/BroadcastSinkWindow.cs  브로드캐스트 수신용 숨김 top-level 창
│  │  └─ Windows/WinEventHook.cs         out-of-context WinEvent 구독
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Input/
│  │  ├─ InputEvent.cs                   24바이트 이벤트 구조체
│  │  ├─ Sources/IInputSource.cs         백엔드 추상화
│  │  ├─ Sources/RawInputSource.cs       Raw Input 싱크(기본)
│  │  ├─ Sources/LowLevelHookSource.cs   WH_MOUSE_LL(폴백)
│  │  ├─ Sources/InputSelfTest.cs        백엔드 자가 진단·생존 확인
│  │  ├─ InputWorker.cs                  병합→게이팅→히트→FSM 루프
│  │  ├─ Gating/GateChain.cs             G0~G5
│  │  ├─ Gating/DesktopSurfaceGate.cs    WindowFromPoint 기반 바탕화면 판정
│  │  ├─ Icons/IIconGuard.cs             아이콘 가드 추상화
│  │  ├─ Icons/FolderViewIconGuard.cs    IFolderView 점유 맵(기본)
│  │  ├─ Icons/IconOccupancyMap.cs       격자 해시 조회 구조
│  │  ├─ Icons/IconMapInvalidator.cs     갱신 트리거 수집·디바운스
│  │  ├─ Icons/UiaCalibrator.cs          UIA 경계 보정
│  │  ├─ Icons/LvmHitTestIconGuard.cs    교차 프로세스 LVM_HITTEST(옵트인)
│  │  ├─ Icons/ModifierOnlyGuard.cs      수정자 키 전략
│  │  ├─ Hit/HitRegionSnapshot.cs        불변 히트 영역 스냅샷
│  │  ├─ Hit/HitTester.cs, ClusterResolver.cs  최근접 판정, 겹침 판정
│  │  ├─ Fsm/PointerStateMachine.cs      포인터 FSM(§4.7)
│  │  └─ InputRouter.cs                  IInputRouter 구현(수명·정책 연동)
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Policy/
│  │  ├─ PolicyState.cs                  상태·우선순위 정의
│  │  ├─ PolicyStateMachine.cs           상태 합성·히스테리시스
│  │  ├─ FullscreenDetector.cs           S1/S2/S3 신호
│  │  ├─ OcclusionCalculator.cs          바탕화면 가시 면적
│  │  ├─ PowerEvents.cs, SessionEvents.cs  전원·세션 알림 어댑터
│  │  └─ PowerPolicyMonitor.cs           IPowerPolicyMonitor 구현
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Ipc/
│  │  ├─ Envelope.cs                     메시지 봉투
│  │  ├─ Messages/HostToUi.cs, UiToHost.cs  페이로드 DTO
│  │  ├─ IpcJsonContext.cs               System.Text.Json 소스 생성 컨텍스트
│  │  ├─ MessageValidator.cs             오리진·크기·형·범위 검증
│  │  ├─ IpcRouter.cs                    type → 핸들러 라우팅
│  │  └─ RateLimiter.cs                  UI→Host 빈도 제한
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Host/
│  │  ├─ Program.cs                      진입점, CLI 분기, 단일 인스턴스
│  │  ├─ app.manifest                    PMv2, asInvoker, supportedOS
│  │  ├─ HostBootstrap.cs                DI 구성·기동 순서
│  │  ├─ ControlPipeServer.cs            --quit/--restore/--settings 제어 파이프
│  │  ├─ Threads/LayerThread.cs, UiThread.cs, Watchdog.cs  스레드 모델(§2.6)
│  │  ├─ WebView/WebViewEnvironmentFactory.cs  환경 옵션·사용자 데이터 폴더
│  │  ├─ WebView/WebViewHost.cs          컨트롤러 수명·설정·메시지 펌프 연결
│  │  ├─ WebView/WebViewSecurity.cs      네비게이션·리소스·권한 가드
│  │  ├─ WebView/UiSessionManager.cs     WebView별 구독·상태 재전송
│  │  ├─ WebView/WebViewProcessMonitor.cs  ProcessFailed 처리
│  │  ├─ Companion/TrayIcon.cs, TrayMenu.cs  트레이 아이콘·네이티브 메뉴
│  │  ├─ Companion/PanelWindow.cs, PanelController.cs, PanelPlacement.cs  패널 창·배치·닫기 규칙
│  │  ├─ Companion/SettingsWindow.cs     설정 창
│  │  ├─ Companion/ExternalLinkOpener.cs 링크 검증·실행
│  │  ├─ Lifecycle/ShutdownCoordinator.cs  정상 종료 시퀀스
│  │  ├─ Lifecycle/CrashHandlers.cs      미처리 예외 최선 노력 복원
│  │  ├─ Lifecycle/AutostartManager.cs   Run 키 등록·StartupApproved 존중
│  │  ├─ Lifecycle/DeepSleepController.cs  딥슬립 진입·복귀
│  │  └─ Diagnostics/DiagCommands.cs     --diag 진단 덤프
│  │
│  ├─ OrcusSolarSystemWallpaperMachine.Guardian/
│  │  ├─ Program.cs                      감시 루프(§3.7.3)
│  │  ├─ CrashLoopGuard.cs               크래시 이력·안전 모드 플래그
│  │  └─ NativeMethods.txt               최소 Win32 목록(DesktopRestorer.cs는 링크 공유)
│  │
│  └─ ui/
│     ├─ package.json / package-lock.json / tsconfig.json / vite.config.ts / eslint.config.js
│     ├─ layer.html / panel.html / settings.html      세 진입점(CSP 메타 포함)
│     └─ src/
│        ├─ shared/ipc/bridge.ts         chrome.webview 래퍼, 봉투·seq·재연결
│        ├─ shared/ipc/contracts.gen.ts  스키마에서 생성된 타입
│        ├─ shared/ipc/guards.ts         수신 메시지 런타임 검증
│        ├─ shared/astro/hermite.ts      3차 Hermite 보간
│        ├─ shared/astro/ephemerisStore.ts  세그먼트 저장·조회
│        ├─ shared/astro/telemetry.ts    거리·광행시·속도·이각·진행률
│        ├─ shared/astro/frames.ts       황도↔적도, 세차(B1875)
│        ├─ shared/astro/constellations.ts  IAU 경계 조회
│        ├─ shared/astro/elements.ts     상태 벡터 → 접촉 요소, 궤도 점 생성
│        ├─ shared/astro/time.ts         JD↔날짜, ΔT 표 조회, 시뮬레이션 시계
│        ├─ shared/i18n/{ko,en}.json, i18n.ts, format.ts
│        ├─ shared/state/*.ts            catalog/settings/time/selection 스토어(Signals)
│        ├─ shared/ui/*.tsx              Chip, Bar, Icon 등 공용 컴포넌트
│        ├─ layer/main.ts                레이어 진입점·수명
│        ├─ layer/scale/scaleFunctions.ts, pchip.ts   IScaleProjection(TS) 구현
│        ├─ layer/projection/project.ts  §6.3 투영(천체·궤도·히트 공용)
│        ├─ layer/layout/layout.ts       Host 레이아웃 적용
│        ├─ layer/scene/SceneRenderer.ts WebGL 렌더러·RT 관리
│        ├─ layer/scene/layers/{Background,Belts,Orbits,Bodies,Moons}.ts
│        ├─ layer/scene/shaders/*.glsl   구체 임포스터, 궤도선, 고리, 별
│        ├─ layer/anim/RenderScheduler.ts  온디맨드 프레임·dirty 플래그
│        ├─ layer/labels/LabelLayout.ts  라벨 충돌 회피
│        ├─ layer/hit/HitRegionPublisher.ts  히트 영역 발행
│        ├─ layer/overlay/{Tooltip,Hud,HighlightRing}.tsx
│        ├─ panel/main.tsx, sections/*.tsx, OrbitMiniDiagram.tsx, MoonSystemDiagram.tsx, ClusterPicker.tsx
│        └─ settings/main.tsx, tabs/*.tsx, TimeMachine.tsx
│
├─ tests/
│  ├─ OrcusSolarSystemWallpaperMachine.Core.Tests/        로그 개인정보 제거, 이벤트 버스
│  ├─ OrcusSolarSystemWallpaperMachine.Ephemeris.Tests/   T-EPH-*
│  ├─ OrcusSolarSystemWallpaperMachine.Data.Tests/        T-DATA-*
│  ├─ OrcusSolarSystemWallpaperMachine.Input.Tests/       T-INP-001/002/004/007(논리)
│  ├─ OrcusSolarSystemWallpaperMachine.Desktop.Tests/     T-LAY-006, 상태 머신·Safe Zone 논리
│  ├─ OrcusSolarSystemWallpaperMachine.Policy.Tests/      T-POL-001(상태 합성)
│  ├─ OrcusSolarSystemWallpaperMachine.Ipc.Tests/         T-IPC-001, T-SEC-002(계약 스냅샷·퍼즈)
│  ├─ OrcusSolarSystemWallpaperMachine.IntegrationTests/  실제 데스크톱 세션 필요(T-LAY-001~005, T-INP-005/006)
│  ├─ ui/                                Vitest(astro·스케일·라벨), Playwright(패널·설정)
│  └─ fixtures/
│     ├─ horizons/                       실제 API 응답 캡처(정상·오류), 골든 벡터
│     └─ shared/                         C#·TS 공용 픽스처(hermite, telemetry, scale)
│
├─ tools/
│  ├─ CatalogBuilder/                    시드 DB·요소 사다리·카탈로그 생성, 공표값 대조, 픽스처 캡처
│  ├─ PoC/                               Phase 0 프로브(LayerProbe, InputProbe, IconProbe, HorizonsProbe, WebViewProbe)
│  ├─ e2e/DesktopRegression.ps1          바탕화면 기능 회귀 자동화(UIA)
│  ├─ perf/                              Measure-Idle.ps1, Measure-Startup.ps1, Soak.ps1, orcussolarsystemwallpapermachine.wprp
│  └─ Restore-Desktop.ps1                앱 없이 동작하는 수동 복구 스크립트
│
├─ installer/OrcusSolarSystemWallpaperMachine.iss  Inno Setup 스크립트(per-user)
└─ build/                                build.ps1, publish.ps1, package.ps1, verify-release.ps1
```

런타임 데이터 배치:

```
%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\
├─ data\app.db, cache.db(+ -wal, -shm)
├─ catalog.d\*.json, textures\           사용자 플러그인
├─ run\layer.lock, crashes.json, safe_mode.flag, restore_state.json
├─ logs\orcussolarsystemwallpapermachine-YYYYMMDD.log  (5파일 × 2MB 롤링)
├─ dumps\                                (최근 5개, 200MB 상한)
├─ snapshot\                             (정적 스냅샷 모드 전용)
└─ WebView2\                             WebView2 사용자 데이터 폴더
```

## 9.2 SQLite DDL

연결 구성: `main = app.db`, `ATTACH cache.db AS cache`, `ATTACH 'file:seed.db?mode=ro&immutable=1' AS seed`. 공통 PRAGMA: `journal_mode=WAL`, `synchronous=NORMAL`, `foreign_keys=ON`, `busy_timeout=2000`, `temp_store=MEMORY`. 쓰기는 단일 쓰기 연결로 직렬화.

### 9.2.1 `app.db`

```sql
CREATE TABLE schema_migrations (
  version      INTEGER PRIMARY KEY,
  name         TEXT    NOT NULL,
  checksum     TEXT    NOT NULL,          -- 스크립트 SHA-256
  applied_utc  TEXT    NOT NULL
);

CREATE TABLE bodies (
  body_id              TEXT PRIMARY KEY,                      -- 'earth', 'orcus', 'vanth'
  parent_id            TEXT REFERENCES bodies(body_id) ON DELETE CASCADE,   -- 행성: 'sun', 위성: 모행성, 태양: NULL
  kind                 TEXT NOT NULL CHECK (kind IN
                         ('star','planet','dwarf_planet','dwarf_candidate','moon','asteroid','comet','spacecraft')),
  subclass             TEXT,                                  -- 'terrestrial','gas_giant','ice_giant','plutoid','plutino',
                                                              -- 'cubewano','resonant','sdo','sednoid','main_belt', …
  name_en              TEXT NOT NULL,
  name_ko              TEXT NOT NULL,
  designation          TEXT,                                  -- '(90482) Orcus'
  mpc_number           INTEGER,
  naif_id              INTEGER,
  horizons_command     TEXT,                                  -- '90482;'
  horizons_alt_command TEXT,                                  -- 'DES=2004 DW;'
  horizons_center      TEXT NOT NULL DEFAULT '500@10',
  ephem_class          TEXT NOT NULL CHECK (ephem_class IN
                         ('fixed','planet_inner','planet_outer','small_body','tno','moon','spacecraft')),
  sample_step_days     REAL NOT NULL CHECK (sample_step_days > 0),
  ttl_days             REAL NOT NULL CHECK (ttl_days > 0),
  -- 물리 제원(미상은 NULL)
  radius_km            REAL CHECK (radius_km IS NULL OR radius_km > 0),
  mass_kg              REAL,
  gm_km3_s2            REAL,
  surface_gravity_ms2  REAL,
  density_gcc          REAL,
  rotation_period_h    REAL,                                  -- 음수 = 역행
  orbital_period_d     REAL,
  axial_tilt_deg       REAL,
  pole_ra_deg          REAL,                                  -- 고리·위성 기준면 회전에 사용
  pole_dec_deg         REAL,
  albedo               REAL,
  temp_k_min           REAL, temp_k_mean REAL, temp_k_max REAL,
  -- 표시
  color_hex            TEXT NOT NULL CHECK (color_hex GLOB '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'),
  texture_key          TEXT,                                  -- 아틀라스 키, NULL = 절차적
  ring_key             TEXT,
  surface_is_artistic  INTEGER NOT NULL DEFAULT 0,            -- 1 = 실측 영상 없음(상상도 고지)
  preset_mask          INTEGER NOT NULL DEFAULT 15,           -- 비트: 1 inner, 2 planets8, 4 kuiper, 8 deep
  display_priority     INTEGER NOT NULL DEFAULT 100,
  visible_default      INTEGER NOT NULL DEFAULT 1,
  -- 발견·서술(다국어 본문·배지·대기·구성·링크는 JSON)
  discovered_year      INTEGER,
  discovered_by        TEXT,
  meta_json            TEXT NOT NULL DEFAULT '{}' CHECK (json_valid(meta_json)),
  -- 출처
  origin               TEXT NOT NULL DEFAULT 'core' CHECK (origin IN ('core','user')),
  source_file          TEXT,
  content_hash         TEXT,
  catalog_version      INTEGER NOT NULL,
  updated_utc          TEXT NOT NULL
) WITHOUT ROWID;

CREATE INDEX ix_bodies_parent ON bodies(parent_id);
CREATE INDEX ix_bodies_kind   ON bodies(kind, display_priority);
CREATE UNIQUE INDEX ux_bodies_mpc  ON bodies(mpc_number) WHERE mpc_number IS NOT NULL;

CREATE TABLE moons (                                           -- kind='moon' 천체의 모행성 중심 궤도 확장(1:1)
  body_id        TEXT PRIMARY KEY REFERENCES bodies(body_id) ON DELETE CASCADE,
  parent_id      TEXT NOT NULL REFERENCES bodies(body_id) ON DELETE CASCADE,
  a_km           REAL CHECK (a_km > 0),                        -- schematic이면 NULL 허용
  e              REAL NOT NULL DEFAULT 0 CHECK (e >= 0 AND e < 1),
  period_d       REAL CHECK (period_d <> 0),                   -- 음수 = 역행(트리톤), schematic이면 NULL 허용
  inc_deg        REAL NOT NULL DEFAULT 0,
  node_deg       REAL NOT NULL DEFAULT 0,
  argp_deg       REAL NOT NULL DEFAULT 0,
  m0_deg         REAL NOT NULL DEFAULT 0,
  epoch_jd_tdb   REAL NOT NULL DEFAULT 2451545.0,
  ref_plane      TEXT NOT NULL DEFAULT 'parent_equator'
                   CHECK (ref_plane IN ('ecliptic','parent_equator','laplace')),
  ref_pole_ra_deg  REAL,                                       -- 라플라스면 등 기준면의 극
  ref_pole_dec_deg REAL,
  ephem_mode     TEXT NOT NULL DEFAULT 'kepler'
                   CHECK (ephem_mode IN ('horizons','kepler','schematic')),
  show_on_main          INTEGER NOT NULL DEFAULT 0,
  show_when_selected    INTEGER NOT NULL DEFAULT 1,
  sort_order     INTEGER NOT NULL DEFAULT 0,
  CHECK (ephem_mode = 'schematic' OR (a_km IS NOT NULL AND period_d IS NOT NULL))
) WITHOUT ROWID;

CREATE INDEX ix_moons_parent ON moons(parent_id, sort_order);

CREATE TABLE orbital_elements (                                -- 사용자·플러그인 요소(코어 사다리는 seed.orbital_elements)
  body_id        TEXT NOT NULL REFERENCES bodies(body_id) ON DELETE CASCADE,
  center         TEXT NOT NULL CHECK (center IN ('sun','ssb','parent')),
  epoch_jd_tdb   REAL NOT NULL,
  frame          TEXT NOT NULL DEFAULT 'ECLIPJ2000' CHECK (frame = 'ECLIPJ2000'),
  model          TEXT NOT NULL CHECK (model IN ('osculating','mean_rates')),
  a_au           REAL NOT NULL CHECK (a_au <> 0),              -- 쌍곡선은 음수
  e              REAL NOT NULL CHECK (e >= 0),
  i_deg          REAL NOT NULL,
  node_deg       REAL NOT NULL,                                -- Ω
  argp_deg       REAL NOT NULL,                                -- ω
  m0_deg         REAL NOT NULL,                                -- 에포크의 평균 근점 이각
  n_deg_per_day  REAL NOT NULL,                                -- Horizons 출력 N을 그대로 저장
  q_au           REAL,                                         -- 근일점 거리
  tp_jd_tdb      REAL,                                         -- 근일점 통과 시각(쌍곡선·혜성)
  -- model='mean_rates' 전용: 율리우스 세기당 변화율 및 장주기 보정항
  a_dot REAL, e_dot REAL, i_dot REAL, l_dot REAL, peri_dot REAL, node_dot REAL,
  term_b REAL, term_c REAL, term_s REAL, term_f REAL,
  valid_from_jd  REAL,
  valid_to_jd    REAL,
  source         TEXT NOT NULL,                                -- 'jpl_approx_pos','horizons_elements','sbdb','user'
  solution_id    TEXT,
  PRIMARY KEY (body_id, center, epoch_jd_tdb)
) WITHOUT ROWID;

CREATE TABLE missions (
  mission_id   TEXT PRIMARY KEY,                               -- 'new_horizons'
  name_en      TEXT NOT NULL,
  name_ko      TEXT NOT NULL,
  agency       TEXT,
  launch_date  TEXT,                                           -- ISO 8601 날짜
  status       TEXT CHECK (status IN ('planned','active','completed','lost','extended')),
  link_id      TEXT,                                           -- 링크는 ID로 간접 참조(§8.5.4)
  meta_json    TEXT NOT NULL DEFAULT '{}' CHECK (json_valid(meta_json))
) WITHOUT ROWID;

CREATE TABLE body_missions (
  body_id      TEXT NOT NULL REFERENCES bodies(body_id)   ON DELETE CASCADE,
  mission_id   TEXT NOT NULL REFERENCES missions(mission_id) ON DELETE CASCADE,
  event_type   TEXT NOT NULL CHECK (event_type IN
                 ('flyby','orbiter','lander','rover','sample_return','impact','observation','planned')),
  event_date   TEXT NOT NULL,                                  -- ISO 8601 (연도만 알면 'YYYY')
  note_ko      TEXT,
  note_en      TEXT,
  PRIMARY KEY (body_id, mission_id, event_type, event_date)
) WITHOUT ROWID;

CREATE TABLE settings (
  key            TEXT PRIMARY KEY,                             -- 'view.preset'
  value_json     TEXT NOT NULL CHECK (json_valid(value_json)),
  schema_version INTEGER NOT NULL DEFAULT 1,
  updated_utc    TEXT NOT NULL
) WITHOUT ROWID;
```

### 9.2.2 `cache.db`

```sql
CREATE TABLE ephemeris_samples (
  body_id   TEXT NOT NULL,
  center    TEXT NOT NULL,                 -- 'sun' | 'ssb' | 'earth' | 모행성 body_id
  jd_tdb    REAL NOT NULL,                 -- J2000 정렬 격자
  x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,          -- AU, ECLIPJ2000
  vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL,       -- AU/day
  run_id    INTEGER NOT NULL,              -- fetch_audit_log.run_id
  PRIMARY KEY (body_id, center, jd_tdb)
) WITHOUT ROWID;                           -- 기본 키가 곧 구간 조회 인덱스

CREATE TABLE ephemeris_coverage (
  body_id         TEXT NOT NULL,
  center          TEXT NOT NULL,
  jd_start        REAL NOT NULL,
  jd_end          REAL NOT NULL,
  step_days       REAL NOT NULL,
  source          TEXT NOT NULL CHECK (source IN ('horizons')),
  solution_id     TEXT,
  payload_sha256  TEXT NOT NULL,
  etag            TEXT,
  fetched_utc     TEXT NOT NULL,
  expires_utc     TEXT NOT NULL,
  last_access_utc TEXT,
  fetch_state     TEXT NOT NULL DEFAULT 'ok' CHECK (fetch_state IN ('ok','blocked')),
  blocked_until_utc TEXT,
  run_id          INTEGER NOT NULL,
  PRIMARY KEY (body_id, center)
) WITHOUT ROWID;

CREATE INDEX ix_coverage_expires ON ephemeris_coverage(expires_utc);

CREATE TABLE fetch_audit_log (
  run_id         INTEGER PRIMARY KEY AUTOINCREMENT,
  started_utc    TEXT NOT NULL,
  finished_utc   TEXT,
  body_id        TEXT,
  endpoint       TEXT NOT NULL,            -- 'horizons.vectors'
  request_params TEXT NOT NULL,            -- 정규화된 파라미터(JSON). 개인정보 없음
  attempt        INTEGER NOT NULL DEFAULT 1,
  http_status    INTEGER,
  outcome        TEXT NOT NULL CHECK (outcome IN
                   ('ok','not_modified','transient_error','permanent_error','validation_error',
                    'skipped_offline','skipped_metered','skipped_breaker','skipped_policy','cancelled')),
  error_code     TEXT,
  error_detail   TEXT,                     -- ≤ 500자, 스크러빙 적용
  api_version    TEXT,
  rows_parsed    INTEGER,
  bytes_received INTEGER,
  duration_ms    INTEGER,
  payload_sha256 TEXT
);

CREATE INDEX ix_audit_body_time ON fetch_audit_log(body_id, started_utc DESC);
CREATE INDEX ix_audit_outcome   ON fetch_audit_log(outcome, started_utc DESC);
```

### 9.2.3 `seed.db` (읽기 전용, 빌드 산출물)

```sql
CREATE TABLE seed_meta (
  key   TEXT PRIMARY KEY,                  -- 'generated_utc','horizons_api_version','span_start_jd','span_end_jd','builder_version'
  value TEXT NOT NULL
) WITHOUT ROWID;

CREATE TABLE seed_segments (               -- 격자 샘플을 BLOB으로 묶어 저장(행 오버헤드 제거, UI로 직접 전달 가능)
  body_id    TEXT NOT NULL,
  center     TEXT NOT NULL,
  jd_start   REAL NOT NULL,                -- 세그먼트 첫 격자 시각(세그먼트 길이: 천체당 약 10년)
  step_days  REAL NOT NULL,
  n          INTEGER NOT NULL,
  data       BLOB NOT NULL,                -- n × 6 × float64 LE (x,y,z,vx,vy,vz). 시각은 jd_start + k·step
  sha256     TEXT NOT NULL,
  solution_id TEXT,
  PRIMARY KEY (body_id, center, jd_start)
) WITHOUT ROWID;

-- seed.orbital_elements: 코어 요소(Standish 8행성 + 에포크 사다리).
-- 컬럼·제약은 §9.2.1의 app.db.orbital_elements와 완전히 동일하며, bodies에 대한 외래 키만 없다
-- (seed.db는 독립 파일이라 app.db를 참조할 수 없음). 빌드 스크립트는 같은 DDL 문자열에서
-- REFERENCES 절만 제거해 생성한다.
```

조회용 뷰(런타임 연결에서 TEMP로 생성): `v_orbital_elements = SELECT * FROM seed.orbital_elements UNION ALL SELECT * FROM main.orbital_elements`.

### 9.2.4 인덱스·보존·복구 정책 요약

| 대상 | 정책 |
|---|---|
| 샘플 구간 조회 | `WHERE body_id=? AND center=? AND jd_tdb BETWEEN ? AND ?` — 기본 키 범위 스캔 |
| 샘플 보존 | §5.5.6. 천체별 창 밖 행 월 1회 삭제, `cache.db` 50MB 상한(LRU) |
| 감사 로그 보존 | 90일 또는 5,000행 |
| 무결성 | 기동 시 `PRAGMA quick_check`(cache), 버전 변경 시 `integrity_check`(app) |
| `cache.db` 손상 | `cache.db.corrupt-<시각>`으로 이름 변경 후 재생성 — 사용자 영향 없음(시드로 동작) |
| `app.db` 손상 | 백업(`app.db.bak-*`) 복원 시도 → 실패 시 재생성 + JSON 재임포트. 설정은 기본값으로 돌아가며 트레이로 알림 |
| `seed.db` 누락·손상 | `seed_meta`·세그먼트 SHA-256 검증 실패 → 케플러 폴백으로 동작, "설치본 복구 필요" 알림 |
| 예상 크기 | `app.db` < 1MB, `cache.db` 통상 2~5MB, `seed.db` 약 13MB(§5.5.2 메모) |

## 9.3 정적 JSON 카탈로그 예시

수치에 관한 원칙: 아래 예시의 물리·궤도 값은 **구조 설명용 반올림값**이다. 실제 `core.catalog.json`은 `tools/CatalogBuilder`가 JPL SBDB·Horizons·문헌 표(`tools/CatalogBuilder/sources/*.csv`, 값마다 출처 열 포함)에서 생성하며, 출처가 없는 값은 `null`(UI 표시 "미상")로 둔다. 손으로 수치를 채우지 않는다.

**현재 공란인 값**: 후보 4개(오르쿠스·콰오아·공공·세드나)의 반지름과 질량은 JPL 물리 제원표에 없어 비워 두었다. 스키마(`bodies.radius_km`, `mass_kg`)와 검증기는 NULL을 허용하고, 화면 크기는 하한 3.0px을 쓴다(§6.5.1). 문헌 출처를 확인하면 출처 열과 함께 채운다.

### 9.3.1 파일 구조와 지구

```json
{
  "$schema": "../contracts/catalog.schema.json",
  "schemaVersion": 1,
  "catalogVersion": 1,
  "generated": {
    "tool": "CatalogBuilder 1.0.0",
    "utc": "2026-12-26T00:00:00Z",
    "sources": ["JPL Horizons", "JPL SBDB", "NSSDC Planetary Fact Sheets", "IAU WGCCRE"]
  },
  "bodies": [
    {
      "id": "earth",
      "parent": "sun",
      "kind": "planet",
      "subclass": "terrestrial",
      "name": { "en": "Earth", "ko": "지구" },
      "designation": null,
      "ids": { "naif": 399, "mpc": null },
      "ephemeris": {
        "class": "planet_inner",
        "horizons": { "command": "399", "altCommand": "3", "center": "500@10" },
        "sampleStepDays": 5,
        "ttlDays": 30,
        "elementsRef": "standish:emb"
      },
      "physical": {
        "radiusKm": 6371.0,
        "massKg": 5.9722e24,
        "gmKm3S2": 398600.44,
        "surfaceGravityMs2": 9.807,
        "densityGcc": 5.513,
        "rotationPeriodH": 23.9345,
        "orbitalPeriodD": 365.256,
        "axialTiltDeg": 23.44,
        "pole": { "raDeg": 0.0, "decDeg": 90.0 },
        "albedo": 0.434,
        "tempK": { "min": 184, "mean": 288, "max": 330 }
      },
      "orbitSummary": { "aAu": 1.000, "e": 0.0167, "iDeg": 0.0 },
      "display": {
        "color": "#5B9BE6",
        "textureKey": "earth",
        "ringKey": null,
        "atmosphereRim": "#7FB7FF",
        "surfaceIsArtistic": false,
        "presets": ["inner", "planets8", "kuiper", "deep"],
        "priority": 30
      },
      "discovery": null,
      "moons": ["moon"],
      "missions": [],
      "i18n": {
        "ko": {
          "classLabel": "암석 행성",
          "summary": "태양에서 세 번째 행성. 표면에 액체 물이 안정적으로 존재한다.",
          "badges": ["위성 1개", "관측 기준점"],
          "atmosphere": "질소 78%, 산소 21%",
          "composition": "철·니켈 핵, 규산염 맨틀과 지각"
        },
        "en": {
          "classLabel": "Terrestrial planet",
          "summary": "Third planet from the Sun, with stable liquid water on its surface.",
          "badges": ["1 moon", "Observer's home"],
          "atmosphere": "78% nitrogen, 21% oxygen",
          "composition": "Iron-nickel core, silicate mantle and crust"
        }
      },
      "links": [
        { "id": "earth.nasa", "label": { "ko": "NASA 지구 개요", "en": "NASA Earth overview" }, "url": "https://science.nasa.gov/earth/" }
      ]
    }
  ]
}
```

### 9.3.2 명왕성 (IAU 왜소행성, 이중계)

```json
{
  "id": "pluto",
  "parent": "sun",
  "kind": "dwarf_planet",
  "subclass": "plutoid",
  "tags": ["tno", "plutino"],
  "name": { "en": "Pluto", "ko": "명왕성" },
  "designation": "(134340) Pluto",
  "ids": { "naif": 999, "mpc": 134340 },
  "ephemeris": {
    "class": "tno",
    "horizons": { "command": "9", "altCommand": "999", "center": "500@10" },
    "sampleStepDays": 120,
    "ttlDays": 180,
    "elementsRef": "ladder:ssb"
  },
  "physical": {
    "radiusKm": 1188.3,
    "massKg": 1.303e22,
    "gmKm3S2": 869.6,
    "surfaceGravityMs2": 0.620,
    "densityGcc": 1.854,
    "rotationPeriodH": -153.29,
    "orbitalPeriodD": 90560,
    "axialTiltDeg": 122.5,
    "pole": { "raDeg": 132.993, "decDeg": -6.163 },
    "albedo": 0.52,
    "tempK": { "min": 33, "mean": 44, "max": 55 }
  },
  "orbitSummary": { "aAu": 39.48, "e": 0.2488, "iDeg": 17.16, "qAu": 29.66, "QAu": 49.31, "resonance": "해왕성 2:3" },
  "display": {
    "color": "#D8C3A5",
    "textureKey": "pluto",
    "surfaceIsArtistic": false,
    "marker": "dwarf",
    "presets": ["kuiper", "deep"],
    "priority": 50
  },
  "discovery": { "year": 1930, "date": "1930-02-18", "by": "Clyde W. Tombaugh", "site": "Lowell Observatory" },
  "moons": ["charon"],
  "minorMoons": [
    { "name": { "en": "Styx", "ko": "스틱스" } },
    { "name": { "en": "Nix", "ko": "닉스" } },
    { "name": { "en": "Kerberos", "ko": "케르베로스" } },
    { "name": { "en": "Hydra", "ko": "히드라" } }
  ],
  "missions": [
    { "mission": "new_horizons", "event": "flyby", "date": "2015-07-14",
      "note": { "ko": "최초의 근접 통과. 하트 모양 지형(톰보 지역)과 질소 빙하 확인.",
                "en": "First flyby; revealed Tombaugh Regio and nitrogen-ice glaciers." } }
  ],
  "i18n": {
    "ko": {
      "classLabel": "왜소행성 · 플루토이드",
      "summary": "카이퍼 벨트에서 가장 큰 천체 중 하나. 카론과 공통 질량중심을 도는 이중계를 이룬다.",
      "badges": ["플루티노 2:3", "위성 5개", "이중계(Pluto–Charon)"],
      "atmosphere": "희박한 질소, 미량의 메탄·일산화탄소",
      "composition": "암석 핵, 물 얼음 맨틀, 질소·메탄 얼음 표면"
    },
    "en": {
      "classLabel": "Dwarf planet · Plutoid",
      "summary": "One of the largest Kuiper belt objects; forms a binary system with Charon.",
      "badges": ["Plutino 2:3", "5 moons", "Binary (Pluto–Charon)"],
      "atmosphere": "Thin nitrogen with traces of methane and carbon monoxide",
      "composition": "Rocky core, water-ice mantle, nitrogen and methane ice surface"
    }
  },
  "links": [
    { "id": "pluto.nasa", "label": { "ko": "NASA 명왕성", "en": "NASA Pluto" }, "url": "https://science.nasa.gov/dwarf-planets/pluto/" }
  ]
}
```

### 9.3.3 (90482) Orcus + Vanth (왜소행성 후보, 위성 포함)

```json
[
  {
    "id": "orcus",
    "parent": "sun",
    "kind": "dwarf_candidate",
    "subclass": "plutino",
    "tags": ["tno"],
    "name": { "en": "Orcus", "ko": "오르쿠스" },
    "designation": "(90482) Orcus",
    "provisionalDesignation": "2004 DW",
    "ids": { "naif": null, "mpc": 90482 },
    "ephemeris": {
      "class": "tno",
      "horizons": { "command": "90482;", "altCommand": "DES=2004 DW;", "center": "500@10" },
      "sampleStepDays": 120,
      "ttlDays": 180,
      "elementsRef": "ladder:ssb",
      "fallbackElements": {
        "center": "sun",
        "frame": "ECLIPJ2000",
        "model": "osculating",
        "epochJdTdb": 2459000.5,
        "aAu": 39.174,
        "e": 0.22701,
        "iDeg": 20.592,
        "nodeDeg": 268.799,
        "argpDeg": 72.310,
        "m0Deg": 181.735,
        "nDegPerDay": 0.0040198,
        "source": "JPL SBDB"
      }
    },
    "physical": {
      "radiusKm": null,
      "massKg": null,
      "gmKm3S2": null,
      "surfaceGravityMs2": null,
      "densityGcc": null,
      "rotationPeriodH": null,
      "rotationNote": { "ko": "불확실(여러 후보 주기가 보고됨)", "en": "Uncertain (several candidate periods reported)" },
      "orbitalPeriodD": 89557,
      "axialTiltDeg": null,
      "pole": null,
      "albedo": 0.23,
      "tempK": { "min": null, "mean": null, "max": 44 }
    },
    "orbitSummary": { "aAu": 39.17, "e": 0.227, "iDeg": 20.59, "qAu": 30.28, "QAu": 48.07, "resonance": "해왕성 2:3" },
    "display": {
      "color": "#B9C4CF",
      "textureKey": null,
      "surfaceIsArtistic": true,
      "marker": "candidate",
      "presets": ["kuiper", "deep"],
      "priority": 60
    },
    "discovery": {
      "year": 2004,
      "date": "2004-02-17",
      "by": "M. E. Brown, C. A. Trujillo, D. L. Rabinowitz",
      "site": "Palomar Observatory"
    },
    "moons": ["vanth"],
    "missions": [],
    "observations": [
      { "facility": "Spitzer / Herschel", "note": { "ko": "열적외선 관측으로 크기와 알베도 추정", "en": "Size and albedo from thermal infrared" } },
      { "facility": "ALMA", "note": { "ko": "오르쿠스와 반트를 분리해 각각의 크기 측정", "en": "Resolved sizes of Orcus and Vanth" } }
    ],
    "i18n": {
      "ko": {
        "classLabel": "왜소행성 후보 · 플루티노",
        "summary": "해왕성과 2:3 공명을 이루는 카이퍼 벨트 천체. 궤도 크기와 주기가 명왕성과 거의 같지만 위상이 반대여서 '반(反)명왕성'으로 불린다.",
        "badges": ["플루티노 2:3", "위성 반트(Vanth)", "명왕성의 거울 궤도"],
        "atmosphere": "확인된 대기 없음",
        "composition": "결정질 물 얼음이 풍부한 표면, 암석·얼음 혼합 내부",
        "nameOrigin": "에트루리아·로마 신화의 저승 신"
      },
      "en": {
        "classLabel": "Dwarf planet candidate · Plutino",
        "summary": "A Kuiper belt object in 2:3 resonance with Neptune. Its orbit mirrors Pluto's in size and period but with opposite phase, earning the nickname 'anti-Pluto'.",
        "badges": ["Plutino 2:3", "Moon: Vanth", "Pluto's mirror orbit"],
        "atmosphere": "No confirmed atmosphere",
        "composition": "Surface rich in crystalline water ice; rock-ice interior",
        "nameOrigin": "Etruscan/Roman god of the underworld"
      }
    },
    "links": [
      { "id": "orcus.sbdb", "label": { "ko": "JPL 소천체 데이터베이스", "en": "JPL Small-Body Database" },
        "url": "https://ssd.jpl.nasa.gov/tools/sbdb_lookup.html#/?sstr=90482" }
    ]
  },
  {
    "id": "vanth",
    "parent": "orcus",
    "kind": "moon",
    "name": { "en": "Vanth", "ko": "반트" },
    "designation": "(90482) Orcus I Vanth",
    "ids": { "naif": null, "mpc": null },
    "ephemeris": { "class": "moon", "sampleStepDays": 0.2, "ttlDays": 30 },
    "moonOrbit": { "mode": "schematic" },
    "physical": { "radiusKm": null, "massKg": null, "albedo": null },
    "display": { "color": "#9A8F8A", "surfaceIsArtistic": true, "priority": 90, "showOnMain": false, "showWhenSelected": true },
    "discovery": { "year": 2005, "by": "M. E. Brown, T.-A. Suer" },
    "i18n": {
      "ko": { "classLabel": "위성", "summary": "오르쿠스 지름의 절반에 가까운 큰 위성. 계의 질량중심이 오르쿠스 밖에 놓일 만큼 질량비가 크다.", "badges": ["오르쿠스의 위성"] },
      "en": { "classLabel": "Moon", "summary": "A large moon nearly half Orcus's diameter; the system barycenter lies outside Orcus.", "badges": ["Moon of Orcus"] }
    }
  }
]
```

- `moonOrbit`의 방향 요소(`incDeg`, `nodeDeg`, `argpDeg`, `m0Deg`, `epochJdTdb`)는 선택 항목이다. 생략하면 스키마 기본값이 적용되고 UI는 "도식적 위치"로 표기한다. CatalogBuilder는 문헌 출처가 있는 위성에 한해 이 값들을 채운다.
- `fallbackElements`는 에포크 사다리(`elementsRef`)를 쓸 수 없을 때(시드 손상)의 단일 에포크 예비값이며, 사용자 플러그인에서는 이 블록이 유일한 요소 소스가 될 수 있다.

### 9.3.4 사용자 플러그인 예시 (`catalog.d\voyager.plugin.json`)

```json
{
  "$schema": "https://app.orcussolarsystemwallpapermachine.example/contracts/catalog.schema.json",
  "schemaVersion": 1,
  "catalogVersion": 1,
  "bodies": [
    {
      "id": "voyager1",
      "parent": "sun",
      "kind": "spacecraft",
      "name": { "en": "Voyager 1", "ko": "보이저 1호" },
      "ephemeris": {
        "class": "spacecraft",
        "horizons": { "command": "-31", "center": "500@10" },
        "sampleStepDays": 10,
        "ttlDays": 7
      },
      "display": { "color": "#F5F58A", "presets": ["deep"], "priority": 80, "orbitStyle": "trail" },
      "i18n": {
        "ko": { "classLabel": "탐사선", "summary": "1977년 발사. 성간 공간에 진입한 최초의 탐사선.", "badges": ["성간 공간"] },
        "en": { "classLabel": "Spacecraft", "summary": "Launched 1977; first spacecraft to enter interstellar space.", "badges": ["Interstellar space"] }
      }
    }
  ]
}
```

파일을 폴더에 넣고 설정 → 카탈로그 → "다시 읽기"(또는 재시작)하면 검증 후 표시된다. 시드에 없는 천체이므로 첫 Horizons 수신 전까지는 표시되지 않고(요소도 없으므로), 설정 창에 "데이터 대기 중"으로 나온다.

## 9.4 Host ↔ WebView2 IPC 계약

### 9.4.1 봉투

```json
{ "v": 1, "type": "host.pointer.event", "seq": 1042, "ts": 1798243200123, "replyTo": null, "payload": { } }
```

| 필드 | 형 | 규칙 |
|---|---|---|
| `v` | int | 프로토콜 메이저. 불일치 메시지는 폐기하고 `ui.error.report`/로그 |
| `type` | string | `host.*`(Host→UI) / `ui.*`(UI→Host). 허용 목록 외는 폐기 |
| `seq` | int | 송신자별 단조 증가. 수신 측은 역전·중복을 로그(디버그) |
| `ts` | int | 송신 시각(Unix ms) |
| `replyTo` | int \| null | 요청-응답형 명령의 원 `seq` |
| `payload` | object | `contracts/ipc/<type>.schema.json`으로 검증 |

검증 순서(Host 수신): ① `args.Source` 오리진 = `https://app.orcussolarsystemwallpapermachine.example` ② 크기 ≤ 256KB ③ 봉투 형식 ④ `type` 허용 목록 + 역할 권한(예: `ui.settings.patch`는 `settings`·`panel` 역할만) ⑤ 페이로드 DTO 역직렬화(알 수 없는 필드 거부) ⑥ 범위 검사 ⑦ 빈도 제한. 실패는 전부 `ipc.reject` 로그(사유 코드)로 남기고 무시한다.

### 9.4.2 초기 핸드셰이크

```
 Host                                         UI (layer)
  │  컨트롤러 생성 → Navigate(layer.html)       │
  │◄───────────── ui.ready ───────────────────│  protocol, role, WebGL2 지원 여부
  │── host.hello ────────────────────────────►│
  │── host.settings.sync ────────────────────►│
  │── host.catalog.sync (청크 1..N) ─────────►│
  │── host.layout.sync ──────────────────────►│
  │── host.time.sync ────────────────────────►│
  │── host.ephem.segment × 구독 천체 수 ──────►│
  │── host.policy.state ─────────────────────►│
  │◄───────────── ui.firstFrame ──────────────│  콜드 스타트 계측, 픽셀 검증 트리거
  │── host.verify.marker ────────────────────►│  (바인딩 검증 시)
  │◄───────────── ui.hitRegions.sync ─────────│
```

`ui.ready` 후 3초 안에 `ui.firstFrame`이 없으면 재로드 1회, 그래도 없으면 컨트롤러 재생성. WebGL2 미지원(`webgl2: false`)이면 UI는 정적 안내 화면을 띄우고 Host는 상호작용을 끈다.

### 9.4.3 Host → UI 메시지

| type | 대상 역할 | 발신 시점 | 페이로드 요약 |
|---|---|---|---|
| `host.hello` | 전체 | `ui.ready` 응답 | `protocol`, `app{version, build, channel}`, `role`, `monitor{id, primary}`, `locale`, `debug` |
| `host.settings.sync` | 전체 | 초기, 설정 변경 | `hash`, `settings{…전체}` |
| `host.catalog.sync` | 전체 | 초기, 카탈로그 변경 | `chunk{index,total}`, `hash`, `bodies[]`, `moons[]`, `missions[]`, `presets`, `deltaT[]`, (패널만) `constellations` |
| `host.layout.sync` | layer | 초기, 모니터·작업 영역·아이콘·설정 변경 | `monitorId`, `boundsPx`, `scale`, `workAreaPx`, `taskbar`, `safeZonePx`, `iconBands[]`, `iconRectsPx[]`, `center`, `rMaxPx`, `hudCorner` |
| `host.time.sync` | 전체 | 초기, 60초 주기, 불연속, 모드·배속 변경, 슬라이더 드래그(≤30Hz) | `mode`, `utcMs`, `jdTdb`, `rate`, `deltaTSec`, `display{tz, offsetMin, label, auto}`, `discontinuity` |
| `host.ephem.segment` | 구독자 | 초기, 캐시 갱신, 범위 요청 응답 | `bodyId`, `center`, `jdStart`, `stepDays`, `n`, `source`, `accuracy`, `solutionId`, `dataB64`, `chunk?` |
| `host.ephem.status` | 전체 | 소스·네트워크 상태 변화 | `network`, `breaker`, `lastSuccessUtc`, `bodies[{id, source, accuracy, coverage}]` |
| `host.policy.state` | 전체 | 정책 상태 전이 | `state`, `fpsCap`, `allowAmbient`, `interaction`, `reducedMotion`, `reasons[]` |
| `host.pointer.event` | layer | 포인터 FSM 전이 | `kind`(hoverPreview/hoverEnter/hoverLeave/press/click/suppress), `bodyId`, `cursorPx`, `tooltip{anchorPx, placement}`, `clusterCount` |
| `host.selection.sync` | layer | 패널 열림·전환·닫힘 | `selectedBodyId`\|null, `highlightOrbit`, `pinned` |
| `host.panel.open` | panel | 클릭 확정 | `mode`(detail/picker), `bodyId` 또는 `candidates[]`, `pinned`, `placement` |
| `host.panel.close` | panel | 닫기 결정 | `reason` |
| `host.lifecycle` | 전체 | 수명 단계 | `phase`(releaseGpu/restoreGpu/suspend/resume/shutdown) |
| `host.verify.marker` | layer | 바인딩 픽셀 검증 | `points[{x,y,color}]`, `durationMs` |
| `host.toast` | panel, settings | 알림 | `level`, `messageKey`, `args` |
| `host.reply` | 요청자 | 요청-응답형 명령 결과 | `ok`, `errorCode`, `data` |

### 9.4.4 UI → Host 메시지

| type | 발신 역할 | 발신 시점 | 페이로드 요약 |
|---|---|---|---|
| `ui.ready` | 전체 | 스크립트 초기화 직후 | `protocol`, `role`, `webgl2`, `maxTextureSize`, `dpr`, `viewport{w,h}`, `uiBuild` |
| `ui.firstFrame` | layer | 첫 프레임 표시 후 | `msSinceNavigation` |
| `ui.hitRegions.sync` | layer | 히트 영역 변경(≥1px) | `monitorId`, `epoch`, `regions[{id,cx,cy,r,z}]`, `tooltipSizePx` |
| `ui.command` | 전체(명령별 권한) | 사용자 조작 | `name`, `args` — 허용 목록은 아래 |
| `ui.settings.patch` | settings, panel | 설정 변경 | `patch{key: value}` — 키·형·범위는 `settings.schema.json` |
| `ui.ephem.requestRange` | 전체 | 타임 머신이 미적재 구간 필요 | `bodies[]`, `jdFrom`, `jdTo`, `priority` |
| `ui.panel.resize` | panel | 콘텐츠 크기 변화 | `widthCssPx`, `heightCssPx` |
| `ui.perf.report` | layer | 10초 주기(디버그 로그 수준) | `frames`, `avgMs`, `p95Ms`, `maxMs`, `drawCalls`, `heapMb` |
| `ui.error.report` | 전체 | JS 오류, 컨텍스트 손실 | `code`, `message`(≤500자), `stackHash`, `fatal` |
| `ui.log` | 전체 | 디버그 빌드 | `level`, `message` |

`ui.command` 허용 목록:

| name | args | 허용 역할 | 응답 |
|---|---|---|---|
| `panel.close` | — | panel | — |
| `panel.pin` | `{pinned}` | panel | — |
| `panel.selectBody` | `{bodyId}` | panel, settings | — |
| `picker.choose` | `{bodyId}` | panel | — |
| `view.setPreset` / `view.setMode` | `{preset}` / `{mode}` | settings | — |
| `time.set` | `{utcMs}` (범위 검사) | settings | — |
| `time.play` / `time.pause` / `time.reset` | `{rate}` / — / — | settings, panel | — |
| `data.refreshNow` / `data.clearCache` | — | settings | `host.reply` |
| `catalog.reload` / `catalog.openFolder` | — | settings | `host.reply`(검증 결과) |
| `openExternal` | `{linkId}` | panel, settings | — |
| `clipboard.copyText` | `{text ≤ 4KB}` | panel, settings | — |
| `app.openLogs` / `app.copyDiagnostics` | — | settings | — |
| `layer.rebind` | — | settings | `host.reply` |
| `app.quit` | — | settings | — |

### 9.4.5 페이로드 예시

**Host → UI: 상태 push**

```json
{ "v": 1, "type": "host.time.sync", "seq": 12, "ts": 1798243200000, "replyTo": null,
  "payload": {
    "mode": "realtime",
    "utcMs": 1798243200000,
    "jdTdb": 2461400.500800741,
    "rate": 1.0,
    "deltaTSec": 69.184,
    "display": { "tz": "Asia/Seoul", "offsetMin": 540, "label": "KST", "auto": true },
    "discontinuity": false
  } }
```

```json
{ "v": 1, "type": "host.layout.sync", "seq": 9, "ts": 1798243200050, "replyTo": null,
  "payload": {
    "monitorId": "DISPLAY1#4c2d0f31",
    "boundsPx": { "x": 0, "y": 0, "w": 1920, "h": 1080 },
    "scale": 1.0,
    "workAreaPx": { "x": 0, "y": 0, "w": 1920, "h": 1032 },
    "taskbar": { "edge": "bottom", "autoHide": false, "rectPx": { "x": 0, "y": 1032, "w": 1920, "h": 48 } },
    "safeZonePx": { "x": 264, "y": 24, "w": 1632, "h": 984 },
    "iconBands": [ { "edge": "left", "rectPx": { "x": 0, "y": 0, "w": 228, "h": 1032 } } ],
    "iconRectsPx": [ [12, 8, 76, 96], [12, 108, 76, 96], [112, 8, 76, 96] ],
    "center": { "x": 1080, "y": 516 },
    "rMaxPx": 468,
    "hudCorner": "top-right"
  } }
```

```json
{ "v": 1, "type": "host.ephem.segment", "seq": 31, "ts": 1798243200400, "replyTo": null,
  "payload": {
    "bodyId": "orcus", "center": "sun",
    "jdStart": 2461265.0, "stepDays": 120, "n": 8,
    "source": "horizons", "accuracy": "precise", "solutionId": "JPL#…",
    "dataB64": "<n × 6 × float64 LE를 base64로 인코딩한 문자열(여기서는 384바이트 → 512자)>"
  } }
```

```json
{ "v": 1, "type": "host.policy.state", "seq": 40, "ts": 1798243201000, "replyTo": null,
  "payload": { "state": "DesktopVisible_Idle", "fpsCap": 60, "allowAmbient": false,
               "interaction": true, "reducedMotion": false, "reasons": [] } }
```

**Host → UI: 포인터 의미 이벤트 / 패널 제어**

```json
{ "v": 1, "type": "host.pointer.event", "seq": 1042, "ts": 1798243260123, "replyTo": null,
  "payload": {
    "kind": "hoverEnter",
    "bodyId": "orcus",
    "cursorPx": { "x": 718, "y": 366 },
    "tooltip": { "anchorPx": { "x": 715, "y": 361 }, "placement": "right-top" },
    "clusterCount": 1
  } }
```

```json
{ "v": 1, "type": "host.panel.open", "seq": 7, "ts": 1798243261500, "replyTo": null,
  "payload": { "mode": "detail", "bodyId": "orcus", "pinned": false, "placement": "left" } }
```

```json
{ "v": 1, "type": "host.selection.sync", "seq": 1043, "ts": 1798243261500, "replyTo": null,
  "payload": { "selectedBodyId": "orcus", "highlightOrbit": true, "pinned": false } }
```

**UI → Host: 히트테스트 동기화**

```json
{ "v": 1, "type": "ui.hitRegions.sync", "seq": 57, "ts": 1798243200900, "replyTo": null,
  "payload": {
    "monitorId": "DISPLAY1#4c2d0f31",
    "epoch": 3,
    "regions": [
      { "id": "sun",   "cx": 1080.0, "cy": 516.0, "r": 24, "z": 0 },
      { "id": "earth", "cx": 1071.0, "cy": 401.4, "r": 16, "z": 20 },
      { "id": "orcus", "cx": 714.6,  "cy": 360.9, "r": 16, "z": 40 }
    ],
    "tooltipSizePx": { "w": 300, "h": 112 }
  } }
```

**UI → Host: 명령 / 설정 / 패널 제어 / 오류 보고**

```json
{ "v": 1, "type": "ui.command", "seq": 4, "ts": 1798243270000, "replyTo": null,
  "payload": { "name": "panel.pin", "args": { "pinned": true } } }
```

```json
{ "v": 1, "type": "ui.settings.patch", "seq": 18, "ts": 1798243300000, "replyTo": null,
  "payload": { "patch": { "view.preset": "kuiper", "view.mode": "tilt", "render.fpsCap": 30 } } }
```

```json
{ "v": 1, "type": "ui.command", "seq": 19, "ts": 1798243310000, "replyTo": null,
  "payload": { "name": "time.set", "args": { "utcMs": 3360528000000 } } }
```

```json
{ "v": 1, "type": "ui.ephem.requestRange", "seq": 20, "ts": 1798243310010, "replyTo": null,
  "payload": { "bodies": ["*visible"], "jdFrom": 2478752.5, "jdTo": 2480212.5, "priority": "interactive" } }
```

(위 두 예시는 타임 머신으로 2076년 중반 — 세드나 근일점 통과 무렵 — 으로 이동하는 경우다. `utcMs = 3360528000000`은 `JD 2479482.5`에 해당하고, 요청 구간은 그 ±2년이다. 히트 영역 예시는 Kuiper+ 프리셋에서 지구가 화면 반경 115px, 오르쿠스가 397px에 놓인 상황이다.)

```json
{ "v": 1, "type": "ui.panel.resize", "seq": 5, "ts": 1798243261620, "replyTo": null,
  "payload": { "widthCssPx": 380, "heightCssPx": 644 } }
```

```json
{ "v": 1, "type": "ui.error.report", "seq": 88, "ts": 1798243400000, "replyTo": null,
  "payload": { "code": "WEBGL_CONTEXT_LOST", "message": "context lost; awaiting restore", "stackHash": null, "fatal": false } }
```

**Host → UI: 요청 응답**

```json
{ "v": 1, "type": "host.reply", "seq": 61, "ts": 1798243500200, "replyTo": 23,
  "payload": { "ok": true, "errorCode": null, "data": { "filesAccepted": 1, "filesRejected": 0, "bodiesAdded": 1 } } }
```

계약 관리: `contracts/ipc/*.schema.json`이 원본. C#은 계약 테스트(T-IPC-001)에서 샘플 페이로드를 스키마로 검증하고 스냅샷으로 고정, TS 타입은 빌드 시 스키마에서 생성한다. 호환 규칙: 선택 필드 추가 = 마이너(양쪽 무시 가능), 필드 제거·의미 변경 = `v` 증가.

## 9.5 주요 인터페이스 시그니처(의사코드)

### 9.5.1 공통 값 형식

```csharp
public readonly record struct StateVector(double X, double Y, double Z, double Vx, double Vy, double Vz);  // AU, AU/day, ECLIPJ2000

public sealed record SampleSegment(
    string BodyId, string Center,            // center: "sun" | "ssb" | "earth" | 모행성 id
    double JdStart, double StepDays, int Count,
    ReadOnlyMemory<double> Data,             // Count × 6
    EphemerisSource Source,                  // Horizons | Seed | Kepler
    AccuracyClass Accuracy,                  // Precise | Approx | ApproxLongTerm(표 2)
    string? SolutionId);

public readonly record struct OrbitalElements(
    ElementCenter Center, ElementModel Model, double EpochJdTdb,
    double A, double E, double IDeg, double NodeDeg, double ArgpDeg, double M0Deg, double NDegPerDay,
    double? Q = null, double? TpJdTdb = null);

public readonly record struct HitRegion(int BodyIndex, float Cx, float Cy, float R, short Z);   // 레이어 클라이언트 물리 px

public readonly record struct PointerSemanticEvent(
    PointerEventKind Kind,                   // HoverPreview | HoverEnter | HoverLeave | Press | Click | ClusterClick | EmptyClick | Suppress
    string? BodyId, string MonitorId, PointI CursorPx, TooltipPlacement? Tooltip, IReadOnlyList<string>? Candidates);
```

### 9.5.2 `IDesktopLayerHost`

```csharp
public interface IDesktopLayerHost : IAsyncDisposable
{
    BindingState State { get; }              // Probing | Binding | Bound | Repairing | ShellLost | WaitingShell | Backoff | Degraded | ShuttingDown
    DesktopTopology Topology { get; }        // Raised | Legacy | Unsplit | None
    IReadOnlyList<LayerSurface> Surfaces { get; }      // 모니터별 { MonitorId, Hwnd, BoundsPx, Scale, Layout }

    event Action<BindingStateChanged> StateChanged;
    event Action<LayerSurface> SurfaceCreated;         // WebViewHost가 컨트롤러를 부착
    event Action<LayerSurface> SurfaceLost;            // 컨트롤러 폐기
    event Action<LayerSurface, SurfaceLayout> LayoutChanged;   // Safe Zone·중심·R_max 재계산 결과

    ValueTask<BindResult> StartAsync(CancellationToken ct);
    ValueTask RequestRebindAsync(RebindReason reason);         // 멱등, 디바운스
    HealthReport Verify();                                     // H1~H7 검사(부작용 없음)
    void SetPolicyVisibility(LayerVisibility visibility);      // Visible | Hidden | SnapshotBitmap(딥슬립)
    DesktopHandleCache GetDesktopHandles();                    // 게이팅용: progman, iconsHost, defView, listView, layers…
    ValueTask RestoreDesktopAsync(RestoreMode mode);           // Graceful | Emergency
}
```

### 9.5.3 `IInputRouter`

```csharp
public interface IInputRouter : IDisposable
{
    InputBackend ActiveBackend { get; }      // RawInput | LowLevelHook | None
    PointerState State { get; }              // Suspended | Idle | HoverPending | Hovering | PressArmed | DragPassThrough
    InputDiagnostics Diagnostics { get; }    // 콜백 지연 히스토그램, 드롭 수, 게이트별 기각 통계, 훅 재설치 횟수

    event Action<PointerSemanticEvent> PointerEvent;           // T-InputWorker에서 발생 → 구독자가 UI 스레드로 게시

    void Start();
    void Suspend(SuspendReason reason);      // 등록 해제/언훅. 목표 ≤ 250ms
    void Resume();
    void UpdateHitRegions(HitRegionSnapshot snapshot);         // 락프리 교체
    void UpdateDesktopHandles(DesktopHandleCache handles);     // 재바인딩 후
    void UpdateExclusionRects(ReadOnlySpan<RectI> taskbarAndPeekZones);
    void ApplySettings(InteractionSettings settings);          // 지연, 수정자 키, 포그라운드 요구, 아이콘 가드 전략
}

public interface IIconGuard
{
    IconGuardStrategy Strategy { get; }      // FolderView | Uia | LvmHitTest | ModifierOnly
    bool IsOverIcon(PointI screenPx);        // 입력 경로: O(1), 블로킹 금지
    IconMapSnapshot Snapshot { get; }        // 사각형·띠(레이아웃·라벨 회피용)
    void Invalidate(IconInvalidateReason reason);              // 디바운스 후 T-Shell에서 재구축
    event Action<IconMapSnapshot> Changed;
}
```

### 9.5.4 `IEphemerisProvider`

```csharp
public interface IEphemerisProvider
{
    /// 요청 구간을 격자에 맞춰 양끝 1칸 여유를 두고 반환. 소스 선택은 §5.9. 네트워크를 기다리지 않는다(INV-4).
    ValueTask<SampleSegment?> GetSegmentAsync(string bodyId, string center, double jdFrom, double jdTo, CancellationToken ct);

    /// 진단·도구용 단일 시각 조회(내부 Hermite).
    StateVector? GetState(string bodyId, string center, double jdTdb);

    EphemerisSourceInfo GetSourceInfo(string bodyId);          // source, accuracy, coverage, lastFetchUtc, solutionId
    IReadOnlyList<BodyEphemerisStatus> GetStatus();
    NetworkHealth Network { get; }                             // Online | Offline | Blocked, 브레이커 상태

    event Action<EphemerisUpdated> Updated;                    // 캐시 갱신·소스 전환 → UiSessionManager가 세그먼트 재전송

    ValueTask<RefreshSummary> RefreshNowAsync(RefreshScope scope, CancellationToken ct);
    ValueTask ClearCacheAsync(CancellationToken ct);
}
```

### 9.5.5 `IOrbitalPropagator`

```csharp
public interface IOrbitalPropagator
{
    bool CanPropagate(string bodyId, double jdTdb);

    /// 순수 함수. 요소의 중심 좌표계에서의 상태 벡터. 할당 없음.
    StateVector Propagate(in OrbitalElements elements, double jdTdb);

    /// 요소 선택(Standish/에포크 사다리) + 중심 변환(SSB→태양, EMB→지구)까지 포함. 결과는 태양 중심.
    StateVector PropagateBody(string bodyId, double jdTdb);

    /// 격자 샘플 생성(폴백 세그먼트 제작).
    void FillGrid(string bodyId, double jdStart, double stepDays, Span<StateVector> destination);

    AccuracyClass EstimateAccuracy(string bodyId, double jdFrom, double jdTo);
}
```

### 9.5.6 `IScaleProjection` (TypeScript — 스케일·투영은 UI 단일 구현)

```ts
export interface IScaleProjection {
  readonly presetId: PresetId;                 // 'inner' | 'planets8' | 'kuiper' | 'deep'
  readonly rMaxAu: number;
  readonly rMaxPx: number;

  /** 태양 거리[AU] → R_max 대비 비율. 단조 증가, C¹ 연속 */
  fraction(rAu: number): number;
  /** 역함수(격자 원·범례용). 이분 탐색 */
  inverseFraction(f: number): number;

  /** 태양 중심 ECLIPJ2000 [AU] → 화면 좌표[CSS px]와 깊이. out을 채워 반환(할당 없음) */
  project(x: number, y: number, z: number, out: ScreenPoint): ScreenPoint;
  /** 궤도 정점 일괄 투영: src(xyz…) → dst(sx, sy, depth…) */
  projectMany(src: Float64Array, dst: Float32Array, count: number): void;

  isVisible(rAu: number): boolean;             // rAu ≤ rMaxAu
  /** 인접 행성 궤도 최소 간격[px] — 제약 C2 검증용 */
  minAdjacentGapPx(planetSemiMajorAxesAu: readonly number[]): number;
}

export function createScaleProjection(preset: ScalePreset, view: ViewState, layout: Layout): IScaleProjection;
export function blendProjections(a: IScaleProjection, b: IScaleProjection, t: number): IScaleProjection;  // 프리셋·뷰 전환
```

### 9.5.7 `IPowerPolicyMonitor`

```csharp
public interface IPowerPolicyMonitor : IDisposable
{
    PolicyState Current { get; }             // §8.2
    PolicySnapshot Snapshot { get; }         // State, FpsCap, AllowAmbient, InteractionAllowed, ReducedMotion, Reasons[]

    event Action<PolicySnapshot> Changed;    // 상태 전이 시에만

    void Start(nint broadcastSinkHwnd);      // 전원·세션·앱바·WinEvent 등록
    void NotifyInteraction(InteractionKind kind);              // Hover | Transition | TimeScrub → 일시 상태 연장
    void SetUserPaused(bool paused);
    void SetGameMode(bool enabled);          // 수동 "상호작용 끄기"
    double GetDesktopVisibleFraction(string monitorId);
}
```

### 9.5.8 Host 명령줄 인터페이스

1.0.5부터 상주 프로그램은 `OrcusSolarSystemWallpaperMachine.App.exe`이고, `--diag`는 읽기 전용 진단 프로그램 `OrcusSolarSystemWallpaperMachine.exe`에 남아 있다. 이미 실행 중일 때 다시 실행하면 그쪽에서 설정 창을 열고 끝낸다(`--autostart`로 실행한 것이면 아무것도 하지 않는다).

| 인자 | 동작 |
|---|---|
| (없음) | 정상 기동. 이미 실행 중이면 기존 인스턴스에 "설정 열기" 전달 후 종료 |
| `--autostart` | 로그온 자동 시작. 이미 실행 중이면 조용히 끝낸다. 바탕화면이 아직 준비되지 않았으면 결합을 다시 시도한다 |
| `--recovered` | Guardian이 크래시 후 재기동. 낡은 잠금 정리 우선 |
| `--restore` | 실행 중이면 끝내고 바탕화면 복원만 수행 후 종료. `--reapply-wallpaper`를 붙이면 등록된 배경 그림도 다시 읽는다 |
| `--quit` | 실행 중 인스턴스에 이름 있는 이벤트로 종료를 요청 |
| `--settings` | 설정 창도 함께 연다. 이미 실행 중이면 그쪽에서 연다 |
| `--no-guardian`, `--no-webgl` | 감시 프로그램 없이 실행 / 2D로 그림 |
| `--self-test <폴더>` | 화면 밖의 가짜 바탕화면에서 전체 흐름을 점검하고 결과와 그림을 저장. 실제 바탕화면과 전역 입력은 쓰지 않음 |
| `--self-test <폴더> --clicks <횟수>` | 가짜 바탕화면에서 클릭을 되풀이하며 놓친 클릭, 패널이 열리는 시간, 늘어나는 메모리와 핸들을 잼 |
| `--self-test <폴더> --idle <초>` | 가짜 바탕화면에서 화면만 띄우고 기다림. `scripts\measure-app.ps1`로 유휴 자원을 잴 때 씀 |
| `--safe-mode` | 레이어·입력 없이 트레이만 |
| `--no-input` | 상호작용 끄고 기동(진단) |
| `--diag <layer\|input\|icons\|ephem\|status\|policy\|all>` | 진단 정보를 JSON으로 표준 출력 후 종료 |
| `--portable` | 실행 파일 옆 `.\data` 사용(= `portable.flag`) |
| `--log-level <Verbose\|Debug\|Information\|Warning>` | 로그 수준 |

---

# 10. 단계별 구현 로드맵 (Phase 0 ~ Phase 6)

## 10.0 개요

| Phase | 기간(시니어 1인 기준) | 핵심 산출물 | 종료 게이트 |
|---|---|---|---|
| 0 | 1주 | PoC 프로브 6종, V-01~V-20 실측 보고서, Horizons 실응답 픽스처 | Go/No-Go 리뷰: 모든 `[V-nn]`이 "가정 확인" 또는 "확정 대안 적용"으로 종결 |
| 1 | 2주 | 솔루션 골격, SQLite·카탈로그, 천체력 엔진, 시드 DB, 단위 테스트 | 오프라인에서 임의 시각의 전 천체 상태 벡터 출력, §11.1 통과 |
| 2 | 2주 | Desktop Layer Manager, Guardian, Safe Zone, 멀티모니터/DPI | 테스트 페이지가 아이콘 뒤에 표시, Explorer 재시작 20/20 복구, 종료·강제 종료 후 원복 |
| 3 | 3주 | 렌더링 엔진(스케일·궤도·천체·캐싱·틸트), IPC | 4개 프리셋·2개 뷰가 예산 내 동작, 시각 스냅샷 승인 |
| 4 | 3주 | 입력 라우터, 아이콘 가드, 툴팁, 상세 패널, 클러스터 선택 | K1·K3·K4 충족 |
| 5 | 2주 | 트레이, 설정, 타임 머신, 정책(스로틀·전체화면), i18n, 자동 시작 | K2·K8 충족 |
| 6 | 2주 | 설치본·포터블, 복구 도구, 로깅·덤프, 성능 튜닝, 최종 QA, 문서 | 전 KPI + §11.2 체크리스트 통과, 릴리스 아티팩트 |

합계 15주. 의존 관계: `P0 → P1 → P2 → P3 → P4 → P5 → P6`가 기본이며, P1(천체력)과 P2(레이어)는 서로 독립이라 인원이 둘이면 병행 가능(13주로 단축).

공통 규칙:

- Phase마다 브랜치 `phase/N-<이름>`, 종료 게이트 통과 후 `main` 병합 + 태그 `v0.N.0`.
- 모든 Phase의 "검증 명령"은 저장소 루트에서 PowerShell로 실행한다.
- 기능 플래그(설정 또는 CLI)로 새 서브시스템을 끌 수 있어야 한다: `--safe-mode`(레이어·입력 끔), `--no-input`, `interaction.enabled`, `data.fetchEnabled`, `policy.deepSleepMinutes = 0`. 각 Phase의 롤백은 이 플래그와 브랜치 되돌리기로 수행한다.
- 실기기 통합 테스트는 1차 개발 머신(25H2)과 23H2 VM 두 곳에서 수행한다.

## 10.1 Phase 0 — 기술 검증 PoC

**목표**: 문서의 모든 `[V-nn]` 가정을 실측으로 확정하고, 불합격 항목은 표의 확정 대안으로 전환한다. PoC 코드는 버리는 코드이며 `src/`에서 참조하지 않는다.

**생성 파일**

| 경로 | 내용 |
|---|---|
| `tools/PoC/LayerProbe/` | 창 계층 덤프, `0x052C` 전송, 테스트 창·WebView 삽입, 종료 후 잔상 검사 |
| `tools/PoC/InputProbe/` | Raw Input / LL 훅 수신·지연 히스토그램, 게이팅 판정 로그 |
| `tools/PoC/IconProbe/` | `IFolderView` 아이콘 위치 덤프, UIA 경계 비교, 점 조회 지연 |
| `tools/PoC/HorizonsProbe/` | 실 API 호출·원문 저장·파서 초안 |
| `tools/PoC/WebViewProbe/` | Explorer 자식 WebView에서 WebGL 프로토타입 씬, rAF·CSP·환경 공유 측정 |
| `tools/PoC/PolicyProbe/` | 전체화면·전원·세션 신호 타임라인 로그 |
| `docs/poc/V-nn-*.md`, `docs/poc/RESULTS.md` | 항목별 실측 기록과 종합 판정 |
| `tests/fixtures/horizons/*.json` | 실제 응답 캡처(정상 19종 + 오류 4종) |

**검증 항목표** — 본문 전체의 `[V-nn]`이 가리키는 곳

| ID | 가정 | 검증 절차 | 합격 기준 | 불합격 시 확정 대안 |
|---|---|---|---|---|
| V-01 | 빌드 26200에서 `0x052C` 후 계층이 §3.1.2(Raised), 23H2에서 §3.1.1(Legacy) | `LayerProbe --dump-tree`를 전송 전/후로 실행, 스타일·소유 PID·Z-order 기록 | 두 다이어그램 중 하나와 일치 | 새 구조를 `Detect()`의 추가 분기로 구현(탐지가 구조 기반이라 설계 불변). 삽입 지점이 없으면 F3 → F4 |
| V-02 | Raised에서 레이어 자식 창은 `WS_EX_LAYERED`가 있어야 그려지고 WebView2가 정상 렌더 | 스타일 유/무 A/B. WebGL 캔버스 10분 애니메이션. 배경 종류·테마·슬라이드쇼 변경 | 검은 화면·깜박임 없음, H4 유지 | (a) 불필요로 판명 → 제거 (b) 창 모드 WebView가 그려지지 않음 → 컴포지션 호스팅(`CreateCoreWebView2CompositionController` + DirectComposition 비주얼을 레이어 창에 연결) |
| V-03 | `WS_DISABLED` 레이어 위의 입력은 전부 바탕화면으로 가고, T-Layer 정지의 영향은 Watchdog으로 제한됨 | 레이어 표시 상태에서 §11.2 B그룹 수동 수행. T-Layer를 5초 강제 정지시키고 바탕화면 반응 측정 | 입력 전달 100%. FailFast 후 2초 내 바탕화면 정상 | Watchdog FailFast 임계를 5초 → 2초로 단축 |
| V-04 | `Progman`의 DPI 컨텍스트가 PMv2이고 혼합 DPI에서 자식 좌표가 정확 | `GetWindowDpiAwarenessContext` 기록. 100%+150% 듀얼에서 레이어 경계 픽셀 검증 | 경계 오차 0px | `SetThreadDpiHostingBehavior(MIXED)` 적용, 모니터별 좌표 보정 |
| V-05 | `CalculateNativeWinOcclusion` 비활성화로 Explorer 자식 WebView의 rAF가 유지됨 | 플래그 유/무로 rAF 호출 수·`visibilityState` 기록, 다른 창으로 가렸다 열기 반복 | 가시 상태에서 rAF 정상(플래그 없이도 정상이면 플래그 제거) | Host 주도 틱 + `setTimeout` 기반 렌더 루프 |
| V-06 | Raw Input 싱크가 바탕화면 포그라운드에서 버튼·이동을 빠짐없이 수신, 고폴링에서도 CPU 영향 미미 | `InputProbe --backend rawinput`: 클릭 1,000회 수신율, 지연 히스토그램, 125/1000Hz 마우스, RDP, 관리자 창 포그라운드 | 버튼 유실 0, p99 ≤ 20µs, 1000Hz 이동 중 Host CPU ≤ 0.3% | `WH_MOUSE_LL`을 기본 백엔드로 승격(§4.3.2 설계 그대로) |
| V-07 | LL 훅 폴백의 콜백 지연과 버튼 스왑·관리자 창 동작 | `InputProbe --backend llhook`, Gen2 GC 강제 유발 중 측정, `LowLevelHooksTimeout` 값 기록 | p99 ≤ 50µs, 최악 ≤ 5ms | 콜백을 네이티브 C 심 DLL로 옮기는 작업을 v1.0 범위로 편입 |
| V-08 | `IFolderView`로 아이콘 위치·격자 간격을 읽고 보정 후 실제 경계와 일치 | `IconProbe --compare-uia`: 아이콘 30개 × 크기 3종 × 격자 맞춤 on/off × 듀얼 모니터 | 오차 ≤ 6px, 100개 구축 ≤ 150ms | UIA 전체 열거를 1순위로(캐시 구조 동일) → 그것도 불가하면 전략 (d)를 기본값으로 |
| V-09 | UIA/MSAA 점 조회 지연과 내부 교차 프로세스 접근 양상 | 조회 100회 지연. Process Monitor로 우리 프로세스가 Explorer에 여는 핸들의 접근 권한 관찰 | p95 ≤ 10ms | 보정을 수동 오프셋 표(뷰 모드 × 아이콘 크기)로 대체하고 UIA 미사용 |
| V-10 | 바탕화면 클릭 직후 패널의 `SetForegroundWindow` 성공률 | 100회 클릭, 성공률 기록(T-UI 분리 구성) | 참고 지표(합격선 없음) | 성공률 < 50%면 "커서가 패널에 들어올 때 활성화 재시도" 추가. 강제 활성화 기법은 채택하지 않음 |
| V-11 | Horizons API: 버전 필드, JD 시작 시각·`STEP_SIZE` 형식, 소천체 지정 해석(`1;` `134340;` `90482;` 등), CSV 열 구성, 오류 형태, `ETag` 유무, 한도 초과 응답 | `HorizonsProbe`가 §5.2.2의 19개 천체 + 오류 4종을 2초 간격으로 요청, 원문 저장, 파서 통과 확인 | 19/19 파싱·헤더 검증 통과 | 지정자·형식은 실측값으로 카탈로그 수정(데이터 변경). 본문 형식이 다르면 파서 정규식 수정. API 자체를 쓸 수 없으면 시드 생성만 SPICE 커널(DE440/441 + 소천체 SPK) 직접 계산으로 전환 |
| V-12 | 위성·TNO 위성·탐사선의 Horizons 제공 여부(301, 501~504, 606, 801, 901, Vanth, −31/−32/−98) | `HorizonsProbe --moons --spacecraft` | 제공 목록 확정 | 미제공 대상은 `kepler`/`schematic` 유지 |
| V-13 | `ABN_FULLSCREENAPP`·`QUNS_*`가 독점/테두리 없는 전체화면, F11 브라우저, 동영상에서 발화 | `PolicyProbe`로 시나리오별 S1/S2/S3 타임라인 | 세 신호의 합집합이 모든 시나리오를 1초 내 감지 | S3(포그라운드 사각형) 폴링을 1초 주기로 강화 |
| V-14 | Explorer 종료 시 레이어 창이 파괴되고 컨트롤러 재생성으로 복구 | `taskkill /f /im explorer.exe` 후 재시작 20회 | 20/20, ≤ 5초, 핸들 누수 없음 | 컨트롤러가 생존하면 `ParentWindow` 재지정 경로 사용 |
| V-15 | `.example` 가상 호스트의 첫 로드 지연 없음, CSP 메타 + Trusted Types에서 Three.js·Preact 동작, 디스크 캐시 인자 유효 | `WebViewProbe`: 네비게이션 타이밍, 콘솔 CSP 위반 수 | 로드: 새 프로필 ≤ 600ms, 재실행 ≤ 400ms. 위반 0 | `WebResourceRequested` 직접 서빙. Trusted Types를 위반하는 라이브러리는 교체 |
| V-16 | GTX 1050에서 WebGL2 씬이 예산 내 | 프로토타입 씬(별 2,500, 궤도 20, 천체 34) 60FPS·유휴 측정 | GPU는 §8.1 목표의 80% 이내, VRAM은 유휴 ≤ 320MB · 활성 ≤ 384MB(1080p, WebView2 GPU 프로세스 전체) | 기본 품질을 Medium으로, MSAA 끔 |
| V-17 | 종료 후 잔상 제거에 `RedrawWindow`로 충분 | 토폴로지별 종료 20회, 픽셀 비교 | 잔상 0 | `SPI_SETDESKWALLPAPER(NULL)` 재적용을 기본 단계로 |
| V-18 | 절전 모드(에너지 세이버) 상태 알림 GUID가 24H2+에서 유효 | 전원 설정 GUID 등록 후 토글 | 알림 수신 | `GetSystemPowerStatus().SystemStatusFlag` 30초 폴링 |
| V-19 | 안티치트 게임과 동시 실행 시 경고·차단 없음(스모크) | 사용자 소유 계정으로 안티치트 계열별 1종, 창 모드·전체화면 각 30분 | 경고·강제 종료 없음(보증은 아님) | README·첫 실행 안내에 "게임 모드" 수동 토글 명시, 해당 PC에서 LL 훅 폴백 금지 설정 제공 |
| V-20 | 같은 사용자 데이터 폴더를 두 UI 스레드의 Environment가 공유 | `WebViewProbe`로 T-Layer·T-UI 각각 환경 생성 | 브라우저 프로세스 1개, 양쪽 정상 | 모든 WebView를 T-Layer에 두고 Watchdog 강화(§2.6) |

**태스크 체크리스트**

- [ ] `LayerProbe`: 계층 덤프(클래스·스타일·확장 스타일·PID·Z-order), `0x052C` 변형 3종, 테스트 창 삽입(F1/F2/F3), 픽셀 검증
- [ ] `LayerProbe`: Explorer 강제 종료 반복, 종료 후 잔상 비교(V-14, V-17)
- [ ] `WebViewProbe`: Explorer 자식 WebView + 프로토타입 씬, rAF·가시성 기록, 환경 공유, CSP(V-02, V-05, V-15, V-16, V-20)
- [ ] `InputProbe`: 두 백엔드, 링 버퍼 초안, 지연 히스토그램, 게이팅 로그(V-06, V-07)
- [ ] `IconProbe`: `IFolderView` 덤프, UIA 비교·보정 계수, 점 조회 지연(V-08, V-09)
- [ ] 패널 창 활성화 실험(V-10), DPI 컨텍스트·혼합 DPI 실험(V-04), T-Layer 정지 실험(V-03)
- [ ] `HorizonsProbe`: 19개 천체 + 위성·탐사선 + 오류 4종 캡처, 파서 초안(V-11, V-12)
- [ ] `PolicyProbe`: 전체화면·전원·세션 신호(V-13, V-18)
- [ ] 안티치트 스모크(V-19)
- [ ] `docs/poc/RESULTS.md`: 항목별 판정, 문서 본문 대비 변경점 목록, 예산표(§8.1) 1차 실측치

**완료 기준(DoD)**

- V-01~V-20 전 항목이 "확인" 또는 "확정 대안 적용"으로 기록됨. 미결 0.
- 23H2와 25H2 양쪽에서 테스트 WebView가 아이콘 뒤에 표시되고 바탕화면 조작이 정상.
- Horizons 실응답 23건이 픽스처로 저장되고 파서 초안이 정상 19건을 통과.
- 확정 대안으로 전환된 항목이 있으면 이 문서의 해당 절을 개정(문서 버전 1.0.x).

**검증 명령·시나리오**

```powershell
dotnet run --project tools/PoC/LayerProbe   -- --dump-tree --send-052c --attach webview --hold 600
dotnet run --project tools/PoC/LayerProbe   -- --explorer-restart 20 --report docs/poc/V-14.json
dotnet run --project tools/PoC/InputProbe   -- --backend rawinput --duration 120 --report docs/poc/V-06.json
dotnet run --project tools/PoC/InputProbe   -- --backend llhook --force-gc --duration 120 --report docs/poc/V-07.json
dotnet run --project tools/PoC/IconProbe    -- --compare-uia --report docs/poc/V-08.json
dotnet run --project tools/PoC/HorizonsProbe -- --set core --interval 2000 --out tests/fixtures/horizons
dotnet run --project tools/PoC/WebViewProbe -- --scene prototype --measure 600 --report docs/poc/V-16.json
dotnet run --project tools/PoC/PolicyProbe  -- --log docs/poc/V-13.log
```

수동 시나리오: 프로브 실행 중 §11.2의 B그룹(T-OS-10~17) 전 항목을 손으로 수행하고 결과를 기록.

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| Raised 토폴로지에서 삽입 자체가 불가 | 컴포지션 호스팅(V-02 대안 b) 시도 → 불가하면 v1.0을 "정적 스냅샷 모드 + 독립 패널"로 축소하는 범위 변경을 Go/No-Go에서 결정. 이 경우 Phase 2·4 범위가 줄고 일정은 유지 |
| PoC 중 Explorer 불안정 | 모든 프로브에 `--hold` 타임아웃과 Ctrl+C 복원 핸들러. 실패 시 `tools/Restore-Desktop.ps1`(Phase 0에서 초안 작성) |
| Horizons 접속 불가 | 캡처는 다른 날 재시도. 파서 개발은 문서화된 형식으로 진행하되 픽스처 확보 전에는 Phase 1의 시드 생성 착수 금지 |
| 일정 초과 | PoC는 판정이 목적. 코드 품질에 시간을 쓰지 않는다. 예비 3일 |

## 10.2 Phase 1 — 솔루션 골격, 캐시/카탈로그, 천체력 엔진

**목표**: UI 없이 명령줄만으로 "임의 시각의 전 천체 상태 벡터"를 정밀/폴백 양쪽 소스에서 얻고, 정확도 표(§11.1)를 자동 테스트로 통과한다.

**생성·수정 파일**

- 루트: `OrcusSolarSystemWallpaperMachine.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `NuGet.config`, `.editorconfig`, `build/build.ps1`
- `src/OrcusSolarSystemWallpaperMachine.Core/*`, `src/OrcusSolarSystemWallpaperMachine.Data/*`, `src/OrcusSolarSystemWallpaperMachine.Ephemeris/*` (§9.1 전 파일)
- `src/OrcusSolarSystemWallpaperMachine.Host/Program.cs`, `Diagnostics/DiagCommands.cs` (콘솔 진단 진입점만)
- `contracts/catalog.schema.json`, `contracts/settings.schema.json`
- `catalog/core.catalog.json`, `missions.json`, `leap_seconds.json`, `constellations_b1875.json`, `link_allowlist.json`, `examples/voyager.plugin.json`
- `tools/CatalogBuilder/*`, `seed/seed.db`(산출물)
- `tests/OrcusSolarSystemWallpaperMachine.Ephemeris.Tests/*`, `tests/OrcusSolarSystemWallpaperMachine.Data.Tests/*`, `tests/fixtures/shared/*`

**태스크 체크리스트**

- [x] 솔루션·중앙 패키지 관리·lockfile·분석기(경고=오류)·`build.ps1`
- [x] Core: `Result`, `AppPaths`(포터블 포함), 로깅 + `PiiScrubber`, `EventBus`. 시계 추상화는 `ISystemClock` 대신 .NET의 `TimeProvider`
- [x] Core: `Debouncer`, `link_allowlist.json`(둘 다 처음 쓰는 Phase 5에서 구현)
- [x] Data: 연결 팩토리(ATTACH·PRAGMA), `MigrationRunner`, `0001_init.sql` 2종, 리포지토리, `SeedReader`, `SettingsService`
- [x] 카탈로그: JSON Schema, `CatalogLoader/Validator/Importer`, 플러그인 폴더 스캔, 거부 사유 보고
- [x] `core.catalog.json`: 주 천체 18 + 위성 15(값은 CatalogBuilder 소스 CSV에서 생성, 출처 열 필수)
- [x] 탐사 임무 9개·사건 15개, 별자리 88개(경계 357구간, 국문 이름 53개). 출처끼리 날짜가 엇갈리거나 UTC로 바꾸면 하루가 달라지는 사건은 `YYYY-MM`까지만 적고 이유를 `mission_events.csv`에 남긴다. 임무 상태는 종료를 확인한 것만 적고 나머지는 null
- [x] 시간계: `TimeScales`, `LeapSecondTable`, `DeltaT`, `ClockDiscontinuityMonitor`, `SimClock`
- [x] 케플러: `KeplerSolver`(타원·쌍곡선·보편 변수), `KeplerPropagator`, `StandishPlanets`, `ElementLadder`, `SunBarycenter`, `LowPrecisionMoon`, `MoonPropagator`
- [x] Horizons: `RequestBuilder`(화이트리스트), `Client`(Polly 파이프라인), `VectorParser`, `ElementsParser`, `ErrorClassifier`
- [x] 샘플: `GridMath`(J2000 정렬), `HermiteInterpolator`, `SegmentEncoder`, `SampleRepository` upsert
- [x] `EphemerisService`(소스 선택·단일 소스 세그먼트), `RefreshScheduler`(TTL·창·우선순위), `NetworkStatus`. 스케줄러를 실제로 시작하고 정책 상태와 창 메시지를 넘기는 일은 상주 모드가 생기는 Phase 2에서 한다
- [x] 보존 정책 잡(유휴 시 호출은 상주 모드에서), `cache.db` 손상 복구
- [x] CatalogBuilder: `verify-standish`(공표 표 대조), `capture-fixtures`(골든 에포크), `build-catalog`
- [x] CatalogBuilder: `build-seed`(1900~2100 벡터 → 세그먼트 BLOB, 재개 가능·원문 캐시, `--dry-run`). 대량 조회는 사용자가 직접 실행하며 아직 하지 않았다
- [x] 진단 CLI: `--diag ephem [--utc …] [--source auto|kepler]`, `--diag status`(설정·네트워크·갱신 대기열, 요청을 보내지 않음)
- [x] 테스트: T-EPH-001~007, 009, 010 / T-DATA-001~004 / 공유 픽스처 생성

**완료 기준(DoD)**

- `dotnet test` 전부 통과, `OrcusSolarSystemWallpaperMachine.Ephemeris` 라인 커버리지 ≥ 85%.
- §11.1의 허용 오차표를 자동 테스트가 통과(Horizons 소스·케플러 폴백 양쪽).
- 네트워크를 끊은 상태에서 `--diag ephem`이 전 천체를 `seed` 소스로 출력, `seed.db`를 치우면 `kepler` 소스로 출력(빈 결과 없음).
- 네트워크 연결 상태에서 스케줄러 1회전이 19건을 간격 ≥ 1.5초로 수행하고 `fetch_audit_log`에 기록.
- 잘못된 플러그인 JSON 10종(스키마 위반·과대 문자열·금지 문자·중복 ID 등)이 모두 거부되고 사유가 보고됨.

**검증 명령·시나리오**

```powershell
pwsh build/build.ps1 -Configuration Release                      # restore(locked) + build(warnaserror)
dotnet test tests/OrcusSolarSystemWallpaperMachine.Ephemeris.Tests -c Release --collect "XPlat Code Coverage"
dotnet test tests/OrcusSolarSystemWallpaperMachine.Data.Tests -c Release
dotnet run --project tools/CatalogBuilder -- verify-standish
dotnet run --project tools/CatalogBuilder -- build-seed --dry-run   # 요청을 보내지 않음. 실제 생성은 선택(seed/README.md)
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag ephem --utc 2026-12-26T00:00:00Z
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag ephem --utc 2026-12-26T00:00:00Z --source kepler
# 오프라인 시나리오: 네트워크 어댑터 비활성화 후 위 두 명령 재실행 → 결과 동일(소스만 seed/kepler)
# 장애 시나리오: hosts 파일로 ssd.jpl.nasa.gov를 차단 → 브레이커 Open 전이와 audit 기록 확인
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| 시드 생성 중 Horizons 한도 초과(벡터 139건 + 사다리 조회, §5.5.2 메모) | 간격 2초, 재개 가능, 원문 디스크 캐시. 하루에 나눠 실행 가능 |
| 에포크 사다리 정확도가 목표 미달 | 사다리 간격을 줄인다(데이터만 변경). 코드 변경 없음 |
| Standish 표 전사 오류 | `verify-standish`가 원문과 대조 + 골든 테스트. 불일치 시 빌드 실패 |
| 저정밀 달 이론 오차 과다 | 달 시드 구간을 2020~2035로 확대(약 +1MB) |
| 롤백 | 이 Phase는 사용자 시스템에 영향이 없다(파일·네트워크만). 브랜치 되돌리기로 충분 |

## 10.3 Phase 2 — Desktop Layer Manager

**목표**: 좌표 격자를 그리는 테스트 페이지를 두 토폴로지 모두에서 아이콘 뒤에 안정적으로 띄우고, Explorer 재시작·디스플레이 변경·종료·강제 종료의 모든 경로에서 바탕화면을 깨끗이 유지한다.

**생성·수정 파일**

- `src/OrcusSolarSystemWallpaperMachine.Desktop/*` 전부
- `src/OrcusSolarSystemWallpaperMachine.Host/`: `app.manifest`, `HostBootstrap.cs`, `Threads/*`, `WebView/WebViewEnvironmentFactory.cs`, `WebViewHost.cs`, `WebViewSecurity.cs`(기본 가드), `Companion/TrayIcon.cs`(종료·복구 메뉴만), `Lifecycle/ShutdownCoordinator.cs`, `CrashHandlers.cs`, `ControlPipeServer.cs`
- `src/OrcusSolarSystemWallpaperMachine.Guardian/*`
- `src/ui/layer.html` + 임시 `src/ui/src/layer/debugGrid.ts`(좌표 격자·Safe Zone 가드·검증 마커)
- `tools/Restore-Desktop.ps1`, `tools/e2e/Explorer-Restart.ps1`
- `tests/OrcusSolarSystemWallpaperMachine.Desktop.Tests/*`, `tests/OrcusSolarSystemWallpaperMachine.IntegrationTests/Layer*`

**태스크 체크리스트**

아래 `[x]`는 코드와 자동 시험(단위 시험, 화면 밖 자체 점검)을 마쳤다는 뜻이다. 실제 바탕화면 확인은 완료 기준에서 따로 하며 절차는 [PHASE2_4_RESULTS.md](PHASE2_4_RESULTS.md)에 있다.

- [x] 창 클래스(`LayerWindow`, `PanelWindow`, `NoticeWindow`), 포그라운드 변경 감시. Win32 선언은 CsWin32 대신 `DesktopNative.cs`에 직접 둠
- [x] `DesktopProbe`(§3.2.2) + `DesktopBinding` 모델, 빌드 번호 로깅
- [x] `LayerWindow`: 생성 절차·스타일·삽입·Z-order(F1/F2/F3)
- [ ] `PixelVerifier` + UI 검증 마커(지금은 창 순서와 스타일만 검사한다)
- [x] `BindingStateMachine` + `ShellWatcher`(TaskbarCreated, Explorer 프로세스 대기) + 백오프
- [x] `LayerHealthChecker`: 창의 존재, 부모, 순서, 스타일, 자리를 5초마다 검사하고 수리
- [x] `MonitorTopology`(장치 이름 기준. EDID 키는 없음), DPI 처리, `layout.monitors` 3모드
- [x] `TaskbarProbe`, `SafeZoneCalculator`
- [x] 스레드 모델: UI 스레드 하나(§2.6), `Watchdog`
- [x] `WebViewEnvironmentFactory`(사용자 데이터 폴더·브라우저 인자), `WebViewHost`(컨트롤러 수명, Bounds, 설정 표), 기본 보안 가드
- [x] `DesktopRestorer`, `LayerLockFile`, 정상 종료 순서
- [x] Guardian: 감시 루프, 복원, 크래시 루프 가드, 안전 모드 플래그
- [ ] Guardian: Native AOT 게시(1.0.6: 하지 않기로 함. 덤프 환경 변수도 설정하지 않는다)
- [x] 단일 인스턴스 뮤텍스 + 종료 요청(`--quit`, `--restore`). `--settings`는 Phase 5
- [x] Phase 1 상주 서비스 연결: 갱신 스케줄러, 캐시 정리(유휴 시), 시계 변경 감지
- [ ] 타 라이브 배경화면 앱 충돌 감지(§3.8)
- [x] `Restore-Desktop.ps1`: 앱의 `--restore` 호출, 실패하면 배경 재적용, `-WhatIf`. Run 키 제거는 `Remove-OrcusSolarSystemWallpaperMachine.ps1`로 나눴다(1.0.6)
- [x] 테스트: 상태 머신, 결합 순서, 복원, 감시, 배치의 단위 시험과 `--self-test`

**완료 기준(DoD)**

- 25H2 실기기(Raised)와 23H2 VM(Legacy)에서 테스트 페이지가 아이콘 뒤·배경 위에 표시되고 픽셀 검증 통과.
- §11.2 A그룹(T-OS-01~09)과 B그룹(T-OS-10~17) 수동 통과(이 시점에는 입력 감지 없음 → 레이어 존재만으로 바탕화면이 영향받지 않음을 확인).
- Explorer 강제 재시작 20회 중 20회 ≤ 5초 내 복구(K6).
- 정상 종료, `taskkill /f`, 관리 예외 강제 발생 세 경우 모두 잔상 없이 원래 배경 복귀.
- 작업 표시줄 4방향·자동 숨김에서 Safe Zone 가드가 정확(오차 ≤ 1px).
- 100%/125%/150%/200% 및 100%+150% 듀얼에서 레이어 경계 정확, 핫플러그·해상도 변경 후 자동 재배치.
- Guardian Private WS ≤ 5MB, Host 유휴 CPU ≈ 0.

**검증 명령·시나리오**

```powershell
dotnet test tests/OrcusSolarSystemWallpaperMachine.Desktop.Tests -c Release
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag layer                 # 토폴로지·핸들·불변식 H1~H7 JSON
pwsh tools/e2e/Explorer-Restart.ps1 -Iterations 20 -MaxRecoverySeconds 5
taskkill /f /im OrcusSolarSystemWallpaperMachine.exe ; Start-Sleep 3 ; dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag layer   # Guardian 복원·재기동 확인
pwsh tools/Restore-Desktop.ps1 -WhatIf
# 수동: 배경 사진→슬라이드쇼→단색 변경, 테마 전환, Win+D, 가상 데스크톱 전환, 모니터 케이블 분리/연결,
#       배율 변경, 절전 진입·복귀, 잠금·해제
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| 교차 프로세스 부모-자식으로 인한 Explorer 정지 | INV-5 준수 + Watchdog + T-Layer 격리. 문제 재현 시 즉시 `--safe-mode` |
| Windows 업데이트로 토폴로지 변경 | 구조 기반 탐지 + Degraded 상태 + 정적 스냅샷 모드(Phase 6에서 완성) |
| 잔상 | `[V-17]` 결과대로 복원 단계 구성, Guardian·잠금 파일·수동 스크립트 |
| 크래시 루프 | 10분 3회 한도 → 안전 모드 |
| 롤백 | 트레이 "끝내기" 또는 `OrcusSolarSystemWallpaperMachine.App.exe --quit` → 자동 복원. 실패 시 `Restore-Desktop.ps1`. 설치 전이므로 잔여물은 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine` 폴더뿐 |

## 10.4 Phase 3 — 렌더링 엔진

**목표**: 실제 천체력으로 구동되는 태양계 씬을 4개 프리셋·2개 뷰로 렌더링하고, 유휴 0 FPS·상호작용 60 FPS를 예산 내에서 달성한다.

**생성·수정 파일**

- `src/ui/`: 빌드 구성 전부, `layer.html`, `src/shared/ipc/*`, `src/shared/astro/*`, `src/shared/state/*`, `src/layer/**`(§9.1)
- `src/OrcusSolarSystemWallpaperMachine.Ipc/*`, `src/OrcusSolarSystemWallpaperMachine.Host/WebView/UiSessionManager.cs`, `WebViewProcessMonitor.cs`
- `contracts/ipc/*.schema.json`(hello, settings, catalog, layout, time, ephem, policy, lifecycle, verify, ready, firstFrame, hitRegions, error, perf)
- `catalog/scale_presets.json`, `assets/textures/*`, `assets/fonts/*`
- `tests/ui/*`(Vitest·Playwright), `tests/OrcusSolarSystemWallpaperMachine.Ipc.Tests/*`

**태스크 체크리스트**

- [ ] Vite 다중 진입점, TS strict, ESLint 규칙(금지: `innerHTML`, `eval`, `dangerouslySetInnerHTML`), CSP 메타
- [ ] IPC: C# `Envelope`·DTO·`IpcJsonContext`·`MessageValidator`·`IpcRouter`·`RateLimiter` / TS `bridge.ts`·생성 타입·가드, 핸드셰이크
- [ ] `UiSessionManager`: 역할별 초기 상태 전송, 구독 관리, 재로드 시 전체 재전송(INV-3)
- [ ] `ephemerisStore.ts` + `hermite.ts`(공유 픽스처로 C#과 동치 검증)
- [ ] `telemetry.ts`, `frames.ts`, `constellations.ts`, `elements.ts`, `time.ts`
- [ ] 스케일: `pchip.ts`, `scaleFunctions.ts`(piecewise/log/power), 프리셋 로더·C1/C2 검증, `blendProjections`
- [ ] `project.ts`(§6.3), 레이아웃 적용
- [ ] `SceneRenderer`: 컨텍스트 옵션, RT-A/RT-B, dirty 플래그, 컨텍스트 손실 복구
- [ ] 레이어 구현: Background(별·성운·격자), Belts, Orbits(쿼드 라인·위상 그라데이션·마커·클리핑), Bodies(임포스터 구체·텍스처·대기 림·고리·글로우), Moons
- [ ] `RenderScheduler`(온디맨드, fpsCap, 60초 틱), 전환 애니메이션(프리셋·뷰·소스 블렌드)
- [ ] `LabelLayout`, HUD(시계·데이터 배지·SIM 배지 자리), Safe Zone 가드(디버그)
- [ ] `HitRegionPublisher`(발행만, 소비는 Phase 4)
- [ ] 품질 등급 자동 선택, 텍스처 아틀라스 제작 파이프라인·라이선스 표
- [ ] `releaseGpu`/`restoreGpu` 처리
- [ ] 디버그 성능 오버레이(프레임 시간·드로 콜·힙), `ui.perf.report`
- [ ] 테스트: T-REN-001~005, T-EPH-008(TS), T-IPC-001, T-SEC-001(기본)

**완료 기준(DoD)**

- 2026-12-26 및 골든 에포크에서 화면상 천체 위치가 기준 투영 계산과 ≤ 1px 일치(T-REN-004의 자동 비교).
- 4개 프리셋 전환·틸트 전환이 기준 하드웨어에서 60FPS(p95 프레임 시간 ≤ 16.7ms).
- 유휴 10분: 씬 프레임 ≤ 11회(60초 틱), GPU ≤ 1%, CPU ≤ 0.3%.
- VRAM 유휴 ≤ 320MB · 활성 ≤ 384MB(§8.1), 레이어 렌더러 JS 힙 ≤ 48MB.
- 렌더러 프로세스 강제 종료 후 5초 내 자동 복구, 상태 손실 없음.
- 시각 스냅샷(프리셋 4 × 뷰 2 × 테마 2) 승인 및 기준 이미지 커밋.
- CSP 위반 0건, 외부 네트워크 요청 0건.

**검증 명령·시나리오**

```powershell
npm --prefix src/ui ci
npm --prefix src/ui run lint ; npm --prefix src/ui run typecheck ; npm --prefix src/ui test
npm --prefix src/ui run build
npx --prefix src/ui playwright test                                   # 스냅샷·CSP 위반 검사
dotnet test tests/OrcusSolarSystemWallpaperMachine.Ipc.Tests -c Release
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --log-level Debug           # 디버그 오버레이로 프레임 시간 확인
pwsh tools/perf/Measure-Idle.ps1 -Minutes 10 -Report out/idle.json
# 수동: 작업 관리자에서 레이어 렌더러 프로세스 종료 → 자동 복구 / 배율 변경 → 선명도 유지 / 프리셋 연타
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| Trusted Types·CSP와 라이브러리 충돌 | `[V-15]`에서 선검증. 충돌 기능은 사용하지 않거나 교체 |
| 4K·내장 GPU 성능 미달 | 품질 등급(렌더 스케일 0.75, MSAA 끔, 입자 감축) |
| 궤도선 품질(얇은 선 AA) | 쿼드 라인 + 셰이더 에지 AA. MSAA 의존 제거 |
| 텍스처 라이선스 | NASA 공개 영상 우선, 출처·라이선스를 `LICENSES.md`에 기록. 불명확한 것은 절차적 표현으로 대체 |
| 롤백 | 레이어는 Phase 2의 디버그 격자 페이지로 되돌릴 수 있다(진입점 교체) |

## 10.5 Phase 4 — 입력 라우터, 히트테스트, 툴팁, 상세 패널

**목표**: 바탕화면 고유 기능을 전혀 해치지 않으면서(K1) 천체 Hover 툴팁과 Click 상세 패널을 제공한다.

**생성·수정 파일**

- `src/OrcusSolarSystemWallpaperMachine.Input/*` 전부
- `src/OrcusSolarSystemWallpaperMachine.Host/Companion/PanelWindow.cs`, `PanelController.cs`, `PanelPlacement.cs`, `ExternalLinkOpener.cs`
- `src/ui/panel.html`, `src/ui/src/panel/**`, `src/ui/src/layer/overlay/{Tooltip,HighlightRing}.tsx`
- `contracts/ipc/`: `host.pointer.event`, `host.selection.sync`, `host.panel.*`, `ui.command`, `ui.panel.resize`
- `tools/e2e/DesktopRegression.ps1`
- `tests/OrcusSolarSystemWallpaperMachine.Input.Tests/*`, `tests/OrcusSolarSystemWallpaperMachine.IntegrationTests/Input*`, `tests/ui/panel/*`

**태스크 체크리스트**

아래 `[x]`는 코드와 자동 시험(단위 시험, 화면 밖 자체 점검)을 마쳤다는 뜻이다. 실제 바탕화면 확인은 완료 기준에서 따로 하며 절차는 [PHASE2_4_RESULTS.md](PHASE2_4_RESULTS.md)에 있다.

- [x] 입력 대기열 + 단위 테스트(유실·순서·포화)
- [x] `RawInputSource`(기본), `LowLevelHookSource`(설정 `interaction.inputBackend = llhook`일 때만), 입력이 끊기면 다시 등록
- [x] `GateChain`: 커서 아래의 창이 바탕화면일 때만 반응
- [x] `FolderViewIconGuard` + `IconOccupancyMap`(격자 해시) + `IconMapInvalidator`(SHChangeNotify 등) + `UiaCalibrator`
- [x] `ModifierOnlyGuard`. `lvmHitTest`는 Explorer의 메모리를 다뤄야 해서 만들지 않고 UIA로 대신한다
- [x] 아이콘 띠 → `SafeZoneCalculator` 연결, 아이콘 사각형 → `host.layout.sync`
- [x] `HitTester`, `ClusterResolver`
- [x] `PointerStateMachine`: 전이표(§4.7.3) 그대로 표 기반 구현 + 표 기반 테스트
- [x] 툴팁 배치(화면이 아이콘을 피해 계산), 확대 구체, 선택 고리
- [x] `PanelWindow`(스타일·DWM 속성·DPI), `PanelPlacement`, 사전 워밍·일시 중단, 라이트 디스미스 규칙
- [ ] 패널 UI(수치와 탐사 기록은 됐고 다이어그램과 막대는 아직 없음): 헤더, 텔레메트리(1Hz), 궤도 미니 다이어그램(SVG)·이심률 막대·경사 게이지, 물리 제원, 위성(위성계 다이어그램), 탐사·관측, 출처
- [x] `ClusterPicker`, 선택 동기화
- [x] 외부 링크(링크 ID·허용 목록)는 Phase 5에서 구현
- [ ] 클립보드 복사
- [ ] 입력 지연 계측(히스토그램 → `--diag input`), 드롭 카운터, 장애 모드 처리(§4.11)
- [ ] `DesktopRegression.ps1`: UIA로 아이콘 선택·더블클릭 실행·드래그 이동·러버밴드·컨텍스트 메뉴·이름 바꾸기 자동 검증(앱 on/off 비교)
- [x] 테스트: 포인터 상태 머신, 히트테스트, 아이콘 지도, 역할별 IPC 권한의 단위 시험과 `--self-test`

**완료 기준(DoD)**

- **K1**: `DesktopRegression.ps1` 전 항목이 앱 실행 여부와 무관하게 동일 결과. §11.2 B그룹 수동 재확인.
- **K3**: 하이라이트 p95 ≤ 50ms, 툴팁 가시 p95 ≤ 250ms(계측 로그 200회).
- **K4**: 패널 첫 페인트 p95 ≤ 150ms(웜).
- 입력 콜백 p99 ≤ 20µs(Raw Input), 30분 사용 중 버튼 이벤트 드롭 0.
- 아이콘 위 호버·클릭 시 툴팁·패널이 뜨지 않음(아이콘 50개 배치에서 오탐 0, 아이콘 생성 직후 300ms 창 제외).
- 천체 위에서 시작한 러버밴드가 클릭으로 오인되지 않음(50회 중 0회).
- 패널: ESC·×·바깥 클릭·포그라운드 이탈로 닫힘, 고정 시 유지, 스크롤·링크·복사 동작, 클릭한 모니터에 배치.
- 겹친 천체 클릭 시 선택 팝오버 표시.

**검증 명령·시나리오**

```powershell
dotnet test tests/OrcusSolarSystemWallpaperMachine.Input.Tests -c Release
pwsh tools/e2e/DesktopRegression.ps1 -All -Baseline out/desktop-baseline.json     # 앱 미실행 기준선
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host ; pwsh tools/e2e/DesktopRegression.ps1 -All -CompareTo out/desktop-baseline.json
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag input                           # 백엔드, 지연 히스토그램, 게이트 통계
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag icons                           # 점유 맵, 보정 계수, 띠
npx --prefix src/ui playwright test tests/ui/panel
# 수동: 1000Hz 마우스로 10분 사용 / 컨텍스트 메뉴 열린 채 천체 위 이동(툴팁 없어야 함) /
#       탐색기에서 바탕화면으로 파일 드래그 / 관리자 권한 창 위 이동 / 듀얼 모니터에서 각각 클릭
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| 아이콘 가드 부정확 | 보정(UIA) → 보수적 셀 사각형 → 수정자 키 전략. 낡은 캐시는 무해(§4.6.3) |
| 패널 활성화 실패 | 설계상 허용(비활성 표시도 사용 가능). `[V-10]` 대안 |
| 입력 백엔드 문제 | 폴백 체인, 최종적으로 `interaction.enabled = false`(레이어는 계속 동작) |
| 안티치트 우려 | 전체화면 감지는 Phase 5지만, 이 Phase에서 트레이 "게임 모드" 수동 토글을 먼저 제공 |
| 롤백 | `--no-input` 또는 설정에서 상호작용 끔 → Phase 3 상태와 동일 |

## 10.6 Phase 5 — 트레이, 설정, 타임 머신, 정책, i18n, 자동 시작

**목표**: 사용자가 제품으로 쓸 수 있는 조작면과, 게임·배터리·원격 환경에서의 자원 절제를 완성한다.

**생성·수정 파일**

- `src/OrcusSolarSystemWallpaperMachine.Policy/*` 전부
- `src/OrcusSolarSystemWallpaperMachine.Host/Companion/TrayMenu.cs`, `SettingsWindow.cs`, `Lifecycle/AutostartManager.cs`, `DeepSleepController.cs`
- `src/OrcusSolarSystemWallpaperMachine.Data/Settings/SettingsService.cs`(검증·변경 이벤트 완성)
- `src/ui/settings.html`, `src/ui/src/settings/**`, `src/ui/src/shared/i18n/*`, HUD SIM 배지
- `contracts/settings.schema.json` 확정, `contracts/ipc/`: `ui.settings.patch`, `ui.ephem.requestRange`, `host.ephem.status`, `host.toast`, `host.reply`
- `tests/OrcusSolarSystemWallpaperMachine.Policy.Tests/*`, `tests/ui/settings/*`

**태스크 체크리스트**

체크한 항목은 구현과 자동 시험을 마쳤다는 뜻이다. 실제 바탕화면에서의 확인은 [PHASE5_RESULTS.md](PHASE5_RESULTS.md)의 절차로 남아 있다.

- [x] 트레이 메뉴(§7.3.1의 구현 범위), 상태 줄, Explorer 재시작 시 재등록. 아이콘 상태 3종은 만들지 않음
- [x] 설정 창(탭 7개, §7.3.2의 구현 범위), 패치 → 검증 → 저장 → 전파, 스키마 범위 검사
- [x] 시점 조절 모드와 고정한 채로 확대·이동(§4.7.5)
- [x] 타임 머신: `SimClock` 연동, 슬라이더·스텝·재생, SIM 배지, 자동 복귀
- [x] 시간대: 자동 감지·KST 폴백·UTC 전환, 시계 불연속 처리
- [x] 전체 화면, 화면 꺼짐, 잠금, 원격 데스크톱, 전원 신호
- [ ] `OcclusionCalculator`(`Occluded` 상태)
- [x] 정책 상태(우선순위·히스테리시스), 입력 해제와 재등록 연동
- [x] GPU 해제·일시 중단·딥슬립(마지막 그림 유지)
- [x] 배터리·절전 모드·RDP 정책
- [ ] 앰비언트 모션(`render.ambient`), 품질 등급(`render.quality`)
- [x] 갱신 스케줄러의 정책 연동(전체화면·절전 시 보류)
- [ ] 데이터 탭(현황·지금 갱신·캐시 비우기), 카탈로그 탭
- [x] i18n: ko/en 전 문자열, Host 문자열, 언어 자동 결정, 누락 키 검사
- [x] 접근성: 텍스트 배율, 고대비, 색맹 팔레트, 모션 줄이기, 패널·설정 키보드 조작
- [x] 자동 시작: Run 키 등록·해제, `StartupApproved` 상태 존중. 실제 레지스트리에는 사용자가 설정을 바꿀 때만 쓰며, 시험은 가짜 저장소로 했다
- [x] 외부 링크의 허용 목록 검사와 실행, 패널 고정

**완료 기준(DoD)**

- **K2**: 유휴 CPU ≤ 0.3%, GPU ≤ 1%(10분). **K8**: 전체화면 진입 후 렌더 정지 ≤ 1초, 입력 해제 ≤ 250ms; 이탈 후 3초 내 복귀.
- §8.2 표의 전 상태에 대해 전이 테스트 통과, 상태별 FPS 상한 준수(프레임 카운터 검증).
- 전체화면 10초 후 VRAM ≤ 30MB, 5분 후 전체 메모리 ≤ 70MB, 복귀 ≤ 2초.
- 모든 설정 항목이 300ms 내 반영되고 재시작 후 유지.
- 타임 머신: 1900~2100 임의 이동, 모든 배속 재생 60FPS, "지금" 복귀, 경계 정지.
- 한국어/영어 전환 시 미번역 문자열 0, 레이아웃 깨짐 0(스냅샷).
- 자동 시작 등록·해제·작업 관리자 비활성화 존중.

**검증 명령·시나리오**

```powershell
dotnet test tests/OrcusSolarSystemWallpaperMachine.Policy.Tests -c Release
npm --prefix src/ui test -- i18n ; npx --prefix src/ui playwright test tests/ui/settings
dotnet run --project src/OrcusSolarSystemWallpaperMachine.Host -- --diag policy                # 현재 상태, 신호, 가시 면적
pwsh tools/perf/Measure-Idle.ps1 -Minutes 10 -Assert                   # K2 자동 판정
# 수동: 전체화면 게임/브라우저 F11/동영상 진입·이탈, 창 최대화로 바탕화면 가림, 모니터 끄기, 잠금,
#       RDP 접속, 전원 분리(노트북), 절전 모드 토글, 시스템 시각 ±1일·±10년 변경, 시간대 변경
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| 전체화면 오탐(예: 최대화된 테두리 없는 앱) | 3신호 합집합 + 3초 이탈 히스테리시스. 오탐의 결과는 "잠시 멈춤"이라 안전 방향 |
| 전체화면 미탐(창 모드 게임) | 수동 "게임 모드" 토글, Raw Input 기본이라 위험 낮음 |
| 딥슬립 복귀 지연·깜박임 | 스냅샷 비트맵 유지 후 첫 프레임에 교체. 문제 시 `policy.deepSleepMinutes = 0` |
| 설정 조합 폭발 | `settings.schema.json` 범위 검증 + 잘못된 값은 기본값으로 교정하고 로그 |
| 롤백 | 정책 서브시스템 끔(`policy.fullscreenSuspend = false` 등)으로 Phase 4 동작 |

## 10.7 Phase 6 — 패키징, 복구 도구, 로깅·덤프, 성능 튜닝, 최종 QA

**목표**: 설치·제거가 깨끗하고, 문제가 생기면 스스로 복구하거나 진단할 수 있으며, 전 KPI를 실측으로 통과하는 v1.0 릴리스를 만든다.

**생성·수정 파일**

- `installer/OrcusSolarSystemWallpaperMachine.iss`, `build/publish.ps1`, `build/package.ps1`, `build/verify-release.ps1`
- `src/OrcusSolarSystemWallpaperMachine.Desktop/Layer/StaticSnapshotFallback.cs`(옵트인 완성)
- `src/OrcusSolarSystemWallpaperMachine.Core/Logging/*`(구조화 이벤트 정리), 덤프 보존 정책
- `tools/perf/*`(Measure-Startup, Soak, WPR 프로필), `tools/Restore-Desktop.ps1` 확정
- `docs/USER_GUIDE.md`, `docs/TROUBLESHOOTING.md`, `README.md`, `assets/textures/LICENSES.md`, 서드파티 고지

**태스크 체크리스트**

1.0.6에서 포터블 ZIP을 먼저 만들었고, 1.0.9에서 같은 파일로 설치 프로그램을 더했다. 포터블은 레지스트리와 시작 메뉴를 건드리지 않아 제거가 폴더 삭제로 끝나고, 서명 없이도 내용을 확인하기 쉽다. 결과와 남은 확인은 [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md)에 있다.

- [x] 게시(`scripts/publish-portable.ps1`): 자체 포함 win-x64, ReadyToRun, 버전, 빌드 경로 제거, 라이선스 수집, 해시. 전체 시드는 `-IncludeSeed`를 줄 때만 넣으며 v0.1.0에는 넣지 않는다. Guardian은 Native AOT가 아니다(ADR-011)
- [x] Inno Setup 설치 프로그램(`installer/OrcusSolarSystemWallpaperMachine.iss`, `scripts/build-installer.ps1`): 관리자 권한 없음, 한국어와 영어, 시작 메뉴, 자동 시작 선택(D-06), WebView2 확인, 제거 전 `--restore`, 자료 삭제 확인
- [x] 설치 프로그램의 실제 설치, 업그레이드, 제거, 다시 켰을 때의 자동 실행 확인
- [x] 제거(`Remove-OrcusSolarSystemWallpaperMachine.ps1`): 종료 → 바탕화면 복원 → 자동 시작 항목 제거 → 사용자 자료 삭제. 뒤의 둘은 요청할 때만 한다. 프로그램 폴더는 사용자가 지운다
- [x] 포터블 ZIP: `portable.flag`, 상대 경로 데이터
- [ ] 정적 스냅샷 모드(§3.2.4). 결합하지 못했을 때의 알림은 있다
- [x] 로그 이벤트 사전(§11.4) 정리, 민감 정보 가림(사용자 폴더, 설치 폴더, 공유 폴더, SID, IP, 이메일)
- [x] 처리하지 못한 예외의 기록, 화면 프로세스 덤프의 보존 상한. 상주 프로그램의 덤프는 기본으로 만들지 않는다(§8.5.6)
- [ ] "진단 정보 복사"
- [x] WebView2 런타임이 없을 때의 안내, 프로세스 실패 처리
- [x] 계측 도구: `scripts/measure-app.ps1`, `scripts/measure-clicks.ps1`, `--self-test`의 `--clicks`와 `--idle`
- [ ] 유휴 10분, 콜드 스타트 10회, 24시간 소크의 실기기 측정
- [ ] §11.2 OS 통합 체크리스트 전수(T-OS-01~46)
- [x] 의존성 취약점 감사(2026-12-27, 0건), SHA-256. 서명은 하지 않았고 연결 지점만 있다
- [x] 문서: 사용자 안내(README.md), 문제 해결, 개인정보·네트워크 고지, 배포 점검표
- [ ] 태그 `v1.0.0`

**완료 기준(DoD)**

- K1~K10 전부 실측 통과(기준 하드웨어).
- §11.2 체크리스트 100% 통과 또는 알려진 제한으로 문서화(차단 결함 0).
- 깨끗한 VM(23H2, 25H2)에서 설치 → 사용 → 업그레이드 → 제거 후 잔여물: 사용자가 보존을 선택한 데이터 폴더 외 없음(파일·레지스트리·프로세스·배경 잔상 0).
- 포터블 실행이 레지스트리와 `%LOCALAPPDATA%`를 건드리지 않음(WebView2 런타임 자체의 흔적 제외).
- 릴리스 산출물: 설치본, 포터블 ZIP, SHA-256, 서드파티 라이선스 고지.

**검증 명령·시나리오**

```powershell
.\scripts\publish-portable.ps1 -SelfTest                      # 게시, 검사, 자체 점검, ZIP, 해시
.\scripts\measure-app.ps1 -Minutes 10                         # 실행 중인 앱의 유휴 자원
.\scripts\measure-app.ps1 -Minutes 1440 -Csv artifacts\soak.csv
.\scripts\measure-clicks.ps1 -Interactive                     # 실제 클릭 1,000회(직접 실행)
.\.dotnet\dotnet.exe list OrcusSolarSystemWallpaperMachine.sln package --vulnerable --include-transitive
# 깨끗한 VM: 설치 → 재부팅(자동 시작) → 사용 → 재설치(업그레이드) → 제거 → 잔여물 검사 스크립트
```

**리스크·롤백**

| 리스크 | 대책 |
|---|---|
| 미서명 실행 파일의 SmartScreen 경고 | 개인 사용은 허용. 공개 배포 전 코드 서명(§12.2 D-03) |
| AV 오탐(Explorer 자식 창 + Raw Input 조합) | 인젝션·메모리 쓰기 없음(INV-2)을 근거로 벤더 오탐 신고. 포터블 ZIP 병행 |
| 제거 후 잔상 | 제거 프로그램이 `--restore`를 먼저 호출. 실패해도 `Restore-Desktop.ps1` 동봉 |
| 성능 목표 미달 | §11.3 의사결정 트리로 병목 격리. 미달 항목은 품질 등급 기본값 조정 → 그래도 안 되면 알려진 제한으로 문서화하고 v1.0.1 과제로 |
| 롤백 | 릴리스 후 문제는 이전 설치본 재설치로 복귀(설정·캐시는 전진 호환만 보장하므로 다운그레이드 시 `app.db` 백업 복원) |

---

# 11. 테스트·QA·검증 및 트러블슈팅 매트릭스

## 11.0 테스트 카탈로그

유형: U = 단위(자동), I = 통합(자동, 실제 데스크톱 세션 필요), E = E2E 스크립트, M = 수동, P = 성능 측정.

| ID | 유형 | 내용 | Phase |
|---|---|---|---|
| T-EPH-001 | U | 시간계 변환: UTC→JD→TT→TDB, 윤초 경계(2016-12-31/2017-01-01), 1972년 이전 ΔT, 왕복 변환 | 1 |
| T-EPH-002 | U | 케플러 솔버 수렴·잔차(e 0~0.97, 쌍곡선, 준포물선), 반복 횟수 상한 | 1 |
| T-EPH-003 | U | JPL 근사 요소 표 1(8행성, 1800~2050년) vs Horizons 골든 — §11.1 B | 1 |
| T-EPH-003b | U | JPL 근사 요소 표 2a+2b(8행성, 2051~2100년) vs Horizons 골든 — §11.1 B | 1 |
| T-EPH-004 | U | 에포크 사다리(Ceres·TNO·세드나) vs Horizons 골든 — §11.1 C | 1 |
| T-EPH-005 | U | Horizons 파서: 실응답 정상 19종, 오류 4종, 변조 입력(단위·좌표계 불일치, 비유한 값, 격자 어긋남, 과대 응답) | 1 |
| T-EPH-006 | U | Hermite 보간 오차: 격자 사이 24개 시각/천체 vs Horizons 직접값 — §11.1 A | 1 |
| T-EPH-006R | 릴리스 | 같은 비교를 임의 시각 1,000점/천체로 확대. 대량 조회가 필요하므로 CI에 넣지 않고 릴리스 전에 한 번 실행 | 6 |
| T-EPH-007 | U/I | 소스 선택·폴백: 캐시 유/무, 시드 유/무, 네트워크 차단, 브레이커 전이, 레이트 제한 준수, 일일 상한 | 1 |
| T-EPH-008 | U(TS) | 텔레메트리(거리·광행시·속도·황경/황위·이각·별자리·진행률) 골든 — §11.1 E | 3 |
| T-EPH-009 | U/I | 시계 불연속(±1일, ±10년), 시간대 변경, 절전 복귀 후 재동기화 | 1, 5 |
| T-EPH-010 | U | 달(지구 중심): Horizons 격자 보간, 저정밀 이론 폴백 — §11.1 D. 위성 kepler 모드 기준면 회전 | 1 |
| T-DATA-001 | U | 마이그레이션: 빈 DB → 최신, 재실행 멱등, 실패 시 백업 복원 | 1 |
| T-DATA-002 | U | 카탈로그 임포트: 코어 해시 변경 감지, 플러그인 정상 3종·불량 10종, core 충돌 거부 | 1 |
| T-DATA-003 | U | 보존 정책: 창 밖 샘플 삭제, 감사 로그 상한, 50MB LRU | 1 |
| T-DATA-004 | U | 손상 복구: 깨진 `cache.db`/`app.db`/`seed.db` 각각에서 기동 | 1 |
| T-IPC-001 | U | 계약: 전 메시지 샘플이 JSON Schema 통과, DTO 직렬화 스냅샷 고정, TS 생성 타입과 일치 | 3 |
| T-LAY-001 | I | 토폴로지 탐지: 실기기(Raised)·VM(Legacy)에서 `Detect()` 결과와 핸들 검증 | 2 |
| T-LAY-002 | I | Z-order 불변식 H4: 배경 변경·테마 변경 후 유지/자동 수리 | 2 |
| T-LAY-003 | E | Explorer 강제 재시작 20회: 복구 시간 ≤ 5초, 누수 없음 | 2 |
| T-LAY-004 | I/M | 해상도·배율·핫플러그·주 모니터 전환·회전 후 레이어 경계 정확 | 2 |
| T-LAY-005 | E | 복원: 정상 종료, `taskkill /f`, 강제 예외, Guardian 동반 종료 후 재기동(낡은 잠금) — 잔상 0 | 2, 6 |
| T-LAY-006 | U | Safe Zone 계산: 작업 표시줄 4방향 × 자동 숨김 × 아이콘 띠 조합 표 | 2 |
| T-LAY-007 | M | 가상 데스크톱 전환, Win+D, Peek, 고대비, 배경 이미지 끔 | 2 |
| T-INP-001 | U | 링 버퍼: 순서 보존, 포화 시 버튼 예약 슬롯, 동시성 스트레스 | 4 |
| T-INP-002 | U/I | 게이팅: 바탕화면/작업 표시줄/피크 영역/타 창/메뉴/플라이아웃 판정 | 4 |
| T-INP-003 | I | 아이콘 가드: 점유 맵 vs UIA 경계, 무효화 트리거별 갱신 | 4 |
| T-INP-004 | U | 포인터 FSM: §4.7.3 전이표 전 행 + 타이밍 경계값 | 4 |
| T-INP-005 | E | **바탕화면 기능 회귀**: 앱 실행 전/후 동일성(선택·더블클릭·드래그·러버밴드·우클릭·이름 바꾸기·드롭) | 4 |
| T-INP-006 | P | 입력 콜백 지연 p50/p99/max, 1000Hz 마우스 CPU 영향 | 4 |
| T-INP-007 | U/M | 클러스터 판정과 선택 팝오버 | 4 |
| T-INP-008 | I | 전체화면 진입 시 입력 등록 해제 ≤ 250ms, 이탈 후 재등록 | 5 |
| T-REN-001 | U(TS) | 스케일: 단조성(C1), 최소 간격(C2), C¹ 연속, 프리셋 표 검증, 역함수 왕복 | 3 |
| T-REN-002 | U(TS) | 투영: 탑다운/틸트 좌표, 방위 규약(+X 오른쪽, 반시계), 깊이 정렬 | 3 |
| T-REN-003 | E | 시각 스냅샷: 프리셋 4 × 뷰 2 × 테마 2, 골든 에포크 고정 | 3 |
| T-REN-004 | U(TS) | 히트 영역 좌표 = 렌더 좌표(같은 `project()`), 배율 100~200%에서 물리 px 변환 | 3 |
| T-REN-005 | U(TS) | 캐시 무효화 매트릭스(§6.8.3): 이벤트별 dirty 플래그 | 3 |
| T-UI-001 | I/P | 툴팁: 배치 후보 순서·반전, 지연·페이드 타이밍, K3 계측 | 4 |
| T-UI-002 | E | 패널: 내용 계층, 스크롤, ESC/×/바깥 클릭/포그라운드 이탈, 고정, 다중 모니터 배치, K4 계측 | 4 |
| T-UI-003 | U | i18n: ko/en 키 집합 동일, 치환자 일치, 최장 문자열 레이아웃 스냅샷 | 5 |
| T-UI-004 | E | 설정: 전 항목 반영 ≤ 300ms, 재시작 후 유지, 범위 밖 값 교정 | 5 |
| T-UI-005 | E | 타임 머신: 임의 이동, 배속 재생, 경계 정지, 현재 복귀, 미적재 구간 처리 | 5 |
| T-UI-006 | U/M | 접근성: 대비 자동 검사, 텍스트 150%, 고대비, 색맹 팔레트, 모션 줄이기, 키보드 조작 | 5 |
| T-UI-007 | M | 트레이 메뉴 전 항목, Explorer 재시작 후 아이콘 재등록 | 5 |
| T-POL-001 | U/I | 정책 FSM: §8.2 전 상태의 진입·이탈·우선순위·히스테리시스 | 5 |
| T-POL-002 | P | 상태별 FPS 상한 준수(프레임 카운터), 유휴 프레임 수 | 5 |
| T-PERF-001 | P | 유휴 CPU/GPU 10분(K2) | 3, 5, 6 |
| T-PERF-002 | P | 호버 반복·타임 스크럽 60초 부하 | 4, 5, 6 |
| T-PERF-003 | P | 메모리·VRAM: 유휴/패널/설정/전체화면/딥슬립 | 6 |
| T-PERF-004 | P | 콜드 스타트 10회(재부팅 직후 포함) | 6 |
| T-PERF-005 | P | 24시간 소크: 메모리·핸들·스레드 추세, 로그 볼륨 | 6 |
| T-SEC-001 | E | CSP 위반 0, 외부 네비게이션·새 창·iframe 차단, 외부 리소스 요청 403 | 3, 6 |
| T-SEC-002 | U | IPC 퍼즈: 잘못된 봉투·미지 타입·과대 메시지·권한 없는 역할·빈도 초과 | 3, 6 |
| T-SEC-003 | U | 외부 링크: 허용 목록, 스킴, 사용자 정보, IDN 혼동, 길이 | 4 |
| T-SEC-004 | U/E | 로그 PII 스캔: 사용자명·프로필 경로·창 제목·파일명 패턴 0건. 단위 부분(이름·경로·IP·이메일)은 Phase 1에서 자동화 | 1, 6 |
| T-SEC-005 | U | 주입 문자열: Horizons 응답·플러그인 카탈로그에 `<script>`·이벤트 핸들러·제어문자 → DOM에 텍스트로만 표시 | 1, 3 |
| T-PKG-001 | M | 깨끗한 VM 설치·제거: 잔여 파일·레지스트리·프로세스·잔상 0 | 6 |
| T-PKG-002 | M | 자동 시작: 등록·해제·작업 관리자 비활성화 존중, 콜드 부팅 기동 | 5, 6 |
| T-PKG-003 | M | 포터블: 레지스트리·`%LOCALAPPDATA%` 미사용 | 6 |
| T-PKG-004 | M | 업그레이드: 실행 중 설치, 설정·캐시 유지, 마이그레이션 | 6 |

## 11.1 천문 위치 정확도 검증

### 11.1.1 전략

1. **골든 픽스처는 기계가 만든다.** `CatalogBuilder capture-fixtures`가 아래 에포크에 대해 Horizons VECTORS(태양 중심·황도 J2000·AU-D)와 OBSERVER 표(지구 중심 적경/적위, 거리, 광행시, 태양 이각, 별자리)를 받아 `tests/fixtures/horizons/golden_*.json`에 원문과 함께 저장한다. 사람이 숫자를 옮겨 적지 않는다.
2. **세 겹 비교**: (A) 캐시·시드 + Hermite vs Horizons 직접값, (B·C) 케플러 폴백 vs Horizons, (E) UI 텔레메트리 vs Horizons OBSERVER.
3. **C#과 TS의 동치**: 같은 입력에 대한 Hermite·텔레메트리 결과를 공유 픽스처로 양쪽에서 검증(INV-7).
4. **불변식 테스트**: 임의 시각 10,000점에서 `q ≤ r ≤ Q`, 각운동량 부호, 에너지 보존(2체 구간) 등.

### 11.1.2 골든 에포크 (TDB)

| 구분 | 에포크 | JD_TDB |
|---|---|---|
| 기준 | J2000.0 (2000-01-01 12:00) | 2451545.0 |
| 2026~2027 | 2026-01-01 00:00 | 2461041.5 |
| | 2026-07-01 00:00 | 2461222.5 |
| | 2026-12-26 00:00 (문서 기준일) | 2461400.5 |
| | 2027-01-01 00:00 | 2461406.5 |
| | 2027-06-21 00:00 | 2461577.5 |
| | 2027-12-31 00:00 | 2461770.5 |
| 스트레스(타임 머신) | 1900-01-01 00:00 | 2415020.5 |
| | 1950-01-01 00:00 | 2433282.5 |
| | 2050-01-01 00:00 | 2469807.5 |
| | 2100-12-31 00:00 | 2488433.5 |
| 근사 요소(8행성만) | 1810~2100년, 10율리우스년 간격 30개 | 2451545.0 + 3652.5·k (k = −19…10) |

대상: 태양(SSB), 8행성, 달(지구 중심), Ceres, 명왕성, 하우메아, 마케마케, 에리스, 오르쿠스, 콰오아, 공공, 세드나.

### 11.1.3 허용 오차표

**A. Horizons 소스(캐시·시드 + Hermite) vs Horizons 직접 조회** — 격자 사이 24개 시각(릴리스 전 1,000점은 T-EPH-006R)

| 대상 | 위치 오차 | 속도 오차 | 화면 오차(1080p) |
|---|---|---|---|
| 8행성·왜소행성·TNO | ≤ 5×10⁻⁶ AU (≈ 750 km) | ≤ 1×10⁻⁷ AU/day | < 0.01px |
| 달(지구 중심) | ≤ 5 km | ≤ 0.05 m/s | — |
| 시각 축 | `JD_TDB` 오차 ≤ 1×10⁻⁸ day (≈ 1 ms) | | |

**B. 케플러 폴백(JPL 근사 요소) vs Horizons** — 허용치 = JPL 공표 오차의 2배

표 1: 1800~2050년의 골든 에포크와 10년 간격 표본(35개 시각)

| 천체 | 태양 중심 황경 오차 | 거리 오차 | 화면 오차(8행성 표준, 1080p) |
|---|---|---|---|
| 수성 | ≤ 30″ | ≤ 2×10³ km (1.3×10⁻⁵ AU) | < 0.1px |
| 금성 | ≤ 40″ | ≤ 8×10³ km (5.3×10⁻⁵ AU) | < 0.1px |
| 지구 | ≤ 40″ | ≤ 1.2×10⁴ km (8×10⁻⁵ AU) | < 0.1px |
| 화성 | ≤ 80″ | ≤ 5×10⁴ km (3.3×10⁻⁴ AU) | < 0.1px |
| 목성 | ≤ 800″ (0.22°) | ≤ 1.2×10⁶ km (8×10⁻³ AU) | ≤ 1.1px |
| 토성 | ≤ 1,200″ (0.33°) | ≤ 3×10⁶ km (2×10⁻² AU) | ≤ 2.0px |
| 천왕성 | ≤ 100″ | ≤ 2×10⁶ km (1.3×10⁻² AU) | ≤ 0.2px |
| 해왕성 | ≤ 20″ | ≤ 4×10⁵ km (2.7×10⁻³ AU) | < 0.1px |

알려진 미달 1건: 천왕성은 유효 구간의 끝인 2050-01-01에서만 황경 오차가 약 114″로 허용치 100″를 넘는다(1810~2040년 최대 46″). 허용치는 늘리지 않고, 테스트는 이 시각을 따로 고정해 변화를 감시한다.

표 2a+2b: 2060~2100년 10년 간격과 2100-12-31(6개 시각). 표 1은 이 구간에서 검증하지 않는다. 등급 `approx-longterm`도 확인한다.

| 천체 | 허용 황경 오차 | 허용 거리 오차 | 실측 최대 |
|---|---|---|---|
| 수성 | ≤ 40″ | ≤ 2×10³ km | 13″ / 1.3×10³ km |
| 금성 | ≤ 80″ | ≤ 1.6×10⁴ km | 17″ / 8.2×10³ km |
| 지구 | ≤ 80″ | ≤ 3×10⁴ km | 22″ / 7.7×10³ km |
| 화성 | ≤ 200″ | ≤ 6×10⁴ km | 137″ / 1.7×10⁴ km |
| 목성 | ≤ 1,200″ | ≤ 2×10⁶ km | 418″ / 5.1×10⁵ km |
| 토성 | ≤ 2,000″ | ≤ 8×10⁶ km | 1,129″ / 1.2×10⁶ km |
| 천왕성 | ≤ 4,000″ | ≤ 1.6×10⁷ km | 578″ / 4.1×10⁶ km |
| 해왕성 | ≤ 800″ | ≤ 8×10⁶ km | 283″ / 2.4×10⁶ km |

**C. 케플러 폴백(에포크 사다리) vs Horizons** — 전 골든 에포크

| 천체 | 각도 오차 | 거리 오차 | 비고 |
|---|---|---|---|
| Ceres | ≤ 0.05° | ≤ 0.002 AU | 사다리 1년 |
| 명왕성·하우메아·마케마케·에리스·오르쿠스·콰오아·공공 | ≤ 0.02° | ≤ 0.01 AU | SSB 요소, 사다리 10년 |
| 세드나 | ≤ 0.02° | ≤ 0.02 AU | SSB 요소, 사다리 25년 |

미달 시 조치는 사다리 간격 축소(데이터 변경)이며 허용치를 늘리지 않는다.

**D. 달 저정밀 이론(최종 폴백)**: 지구 중심 황경 ≤ 0.5°, 거리 ≤ 5,000 km.

**E. 텔레메트리(UI `astro` 모듈) vs Horizons OBSERVER** — 정밀 소스 기준

| 항목 | 허용 오차 |
|---|---|
| 태양 거리 / 지구 거리 | ≤ 1×10⁻⁵ AU |
| 편도 광행시 | ≤ 0.1 s |
| 공전 속도 | ≤ 0.01 km/s |
| 황경·황위(태양 중심 J2000) | ≤ 0.001° |
| 태양 이각 | ≤ 0.01° |
| 별자리 | Horizons 판정과 일치(경계 0.05° 이내 표본은 제외) |
| vis-viva 교차 검증 | `\|v_state − v_visviva\| / v ≤ 0.5%`(케플러 소스에서는 ≤ 10⁻⁹) |

### 11.1.4 스모크 범위 (사람이 눈으로 확인하는 1차 점검)

2026-12-26 기준 태양 거리의 **근사** 기대 범위. 2체 근사로 추정한 값에 여유를 둔 것이며, 정식 합격 판정은 위의 골든 픽스처다. `--diag ephem` 출력이 이 범위를 벗어나면 단위·좌표계·에포크 실수를 의심한다.

| 천체 | 기대 범위 [AU] | 천체 | 기대 범위 [AU] |
|---|---|---|---|
| 수성 | 0.307 ~ 0.467 (궤도 범위) | Ceres | 2.55 ~ 2.98 (궤도 범위) |
| 금성 | 0.718 ~ 0.728 (궤도 범위) | 명왕성 | 35.3 ~ 36.0 |
| 지구 | 0.983 ~ 0.984 (근일점 약 8일 전) | 하우메아 | 49.5 ~ 50.5 |
| 화성 | 1.60 ~ 1.67 | 마케마케 | 52.3 ~ 53.1 |
| 목성 | 5.28 ~ 5.39 | 에리스 | 95.0 ~ 96.0 |
| 토성 | 9.35 ~ 9.50 | 오르쿠스 | 47.7 ~ 48.1 (원일점 부근) |
| 천왕성 | 19.3 ~ 19.5 | 콰오아 | 41.9 ~ 45.5 (궤도 범위) |
| 해왕성 | 29.8 ~ 29.95 | 공공 | 89 ~ 91 |
| | | 세드나 | 82 ~ 84.5 (2076년 근일점을 향해 접근 중) |

## 11.2 Windows 11 OS 통합 엣지케이스 체크리스트

방법: A = 자동/스크립트, M = 수동. 23H2 VM과 25H2 실기기 양쪽에서 수행(표시가 없으면 양쪽).

| ID | 시나리오 | 기대 결과 | 방법 |
|---|---|---|---|
| **A. 레이어·셸** | | | |
| T-OS-01 | 23H2(22631) 기동 | Legacy 토폴로지로 바인딩, 아이콘 뒤 표시 | A |
| T-OS-02 | 24H2(26100)/25H2(26200) 기동 | Raised 토폴로지로 바인딩, H4 성립 | A |
| T-OS-03 | 배경 종류 변경(사진/단색/슬라이드쇼/Spotlight) | 레이어 유지 또는 5초 내 자동 수리 | M |
| T-OS-04 | 테마·다크 모드·강조색 전환 | 레이어 유지, 패널 테마 동기화 | M |
| T-OS-05 | `taskkill /f /im explorer.exe` 후 재시작 | ≤ 5초 복구, 트레이 아이콘 재등록 | A |
| T-OS-06 | Explorer 연속 3회 크래시 | 매회 복구, 백오프 동작, 누수 없음 | A |
| T-OS-07 | Win+D, 바탕화면 보기 버튼, Peek | 레이어 정상, 고정 패널 유지·비고정 패널 닫힘 | M |
| T-OS-08 | 가상 데스크톱 생성·전환·삭제 | 모든 데스크톱에 레이어 표시, 패널 정책 준수 | M |
| T-OS-09 | 고대비 모드, "바탕 화면 배경 이미지 표시" 끔 | 바인딩 성공 또는 Degraded 안내(멈춤·빈 화면 없음) | M |
| **B. 바탕화면 기능 보존** | | | |
| T-OS-10 | 아이콘 단일 클릭 선택, Ctrl/Shift 다중 선택 | 앱 미실행 시와 동일. 툴팁·패널 안 뜸 | A |
| T-OS-11 | 아이콘 더블클릭 실행(파일·폴더·바로가기) | 정상 실행 | A |
| T-OS-12 | 아이콘 드래그 이동(자동 정렬 on/off, 격자 맞춤 on/off) | 정상 이동, 드래그 중 호버 억제, 종료 후 맵 갱신 | A |
| T-OS-13 | 러버밴드 범위 선택(빈 영역·천체 위에서 시작) | 정상 선택, 패널 안 열림 | A |
| T-OS-14 | 우클릭 컨텍스트 메뉴(빈 영역·아이콘·천체 위), 하위 메뉴 조작 | 정상 표시, 메뉴 열린 동안 툴팁 없음 | A/M |
| T-OS-15 | 드래그 앤 드롭: 탐색기→바탕화면, 바탕화면→탐색기·휴지통 | 정상 동작 | M |
| T-OS-16 | 이름 바꾸기(F2), 키보드 화살표 탐색, Delete, Ctrl+휠 아이콘 크기 | 정상 동작, 크기 변경 후 맵·보정 갱신 | M |
| T-OS-17 | "바탕 화면 아이콘 표시" 해제 | 전 영역에서 호버·클릭 동작, 다시 켜면 가드 복귀 | M |
| **C. 작업 표시줄** | | | |
| T-OS-18 | 자동 숨김 on/off | Safe Zone 재계산, 피크 영역에 HUD·툴팁 없음 | A/M |
| T-OS-19 | 작업 표시줄 위치 변형(상/좌/우 — 도구 사용 환경), 보조 모니터 작업 표시줄 | 사각형 기반으로 정확히 회피 | M |
| T-OS-20 | 시작 메뉴·알림 센터·빠른 설정·위젯 열림 | 그 위와 주변에서 호버 억제 | M |
| **D. 전체화면·게임** | | | |
| T-OS-21 | 독점 전체화면 D3D 게임 | ≤ 1초 렌더 정지, 입력 해제, 10초 후 VRAM 반환 | M |
| T-OS-22 | 테두리 없는 전체화면 게임 | 위와 동일(S3 신호) | M |
| T-OS-23 | 안티치트 게임 동시 실행 스모크 | 경고·차단 없음(보증 아님, 결과 기록) | M |
| T-OS-24 | 브라우저 F11, 전체화면 동영상 | 렌더 정지, 종료 후 3초 내 복귀 | M |
| T-OS-25 | 프레젠테이션 모드, 방해 금지 | 렌더 정지 또는 정책대로 | M |
| **E. 디스플레이** | | | |
| T-OS-26 | 해상도 변경(1080p ↔ 720p ↔ 4K) | 재배치, 선명도 유지, 품질 등급 재평가 | M |
| T-OS-27 | 배율 런타임 변경(100/125/150/200%) | 경계 정확, 히트 영역 정합, 텍스트 선명 | M |
| T-OS-28 | 듀얼 모니터 DPI 불일치(100% + 150%), 주 모니터 전환 | 모니터별 정확, `span` 자동 강등 | M |
| T-OS-29 | 모니터 핫플러그, 복제/확장 전환, 세로 회전 | 레이어 추가·제거·재배치, 패널 이동 | M |
| T-OS-30 | HDR on/off, 야간 모드 | 표시 이상 없음(색 과포화 시 알려진 제한으로 기록) | M |
| **F. 전원·세션** | | | |
| T-OS-31 | 절전(S3/모던 스탠바이) 복귀 | 2초 내 현재 시각으로 스냅, 헬스 체크 통과 | M |
| T-OS-32 | 최대 절전 복귀, 빠른 시작 부팅 | 정상 기동·복귀 | M |
| T-OS-33 | 디스플레이 끄기(전원 설정·모니터 버튼) 후 복귀 | 꺼진 동안 0 FPS, 복귀 즉시 표시 | M |
| T-OS-34 | 잠금·해제, 사용자 전환 | 잠금 중 정지, 해제 후 복귀 | M |
| T-OS-35 | 원격 데스크톱 접속·해제 | `RemoteSession` 정책 적용, 콘솔 복귀 시 정상 | M |
| T-OS-36 | 전원 분리, 절전 모드 토글(노트북) | 상한 30FPS / 이벤트 구동 전환 | M |
| **G. 네트워크·시간** | | | |
| T-OS-37 | 네트워크 없이 콜드 기동 | 첫 프레임 ≤ 2.5초, 배지 "시드/오프라인" | A |
| T-OS-38 | 방화벽 아웃바운드 차단, 캡티브 포털, TLS 가로채기 프록시 | 폴백 동작, 인증서 오류 시 수신 거부·브레이커 Open | M |
| T-OS-39 | 시스템 시각 수동 변경(±1일, ±10년), 시간대 변경, 자동 동기화 | 즉시 스냅, 표시 시간대 갱신 | A/M |
| T-OS-40 | 종량제 연결 | 갱신 보류(설정으로 허용 가능) | M |
| **H. 수명주기** | | | |
| T-OS-41 | 콜드 부팅 후 로그온 자동 시작 | 셸 준비 후 기동, 로그온 지연 체감 없음 | M |
| T-OS-42 | 작업 관리자로 Host 강제 종료 | Guardian이 복원·재기동, 3회 반복 시 안전 모드 | A |
| T-OS-43 | 설치·업그레이드·제거, 포터블 | T-PKG-001~004 | M |
| T-OS-44 | WebView2 런타임 업데이트 직후, 런타임 부재 | 유휴 시 재생성 / 안내 화면 | M |
| T-OS-45 | 타 라이브 배경화면 앱과 동시 실행 | 충돌 알림, Z-order 다툼 없음 | M |
| T-OS-46 | 24시간 연속 실행(일상 사용 혼합) | K9 충족 | A |

## 11.3 성능 프로파일링 방법 및 병목 진단

### 11.3.1 도구

| 대상 | 도구 | 보는 것 |
|---|---|---|
| CPU·깨어남 | Windows Performance Recorder(`tools/perf/orcussolarsystemwallpapermachine.wprp`) → WPA "CPU Usage (Precise)" | 프로세스·스레드별 CPU, 컨텍스트 스위치, 타이머 깨어남 |
| GPU | `typeperf "\GPU Engine(*)\Utilization Percentage"`, `"\GPU Process Memory(*)\Dedicated Usage"`, 작업 관리자 GPU 열 | 엔진별 사용률, 프로세스별 VRAM |
| 프레임 | PresentMon(`msedgewebview2.exe` 대상), 디버그 성능 오버레이, `ui.perf.report` | 프레임 시간 분포, 드로 콜 |
| 렌더러 내부 | 디버그 빌드에서 DevTools Performance·Memory 패널 | 스크립트·레이아웃·페인트, 힙 스냅샷 |
| Host | `dotnet-counters`(GC, 할당률, 스레드풀), `dotnet-trace`(CPU 샘플·GC 이벤트) | 할당 핫스폿, GC 정지 |
| 입력 | 내장 히스토그램(`--diag input`) | 콜백 지연 p50/p99/max, 드롭 |
| 메모리 | VMMap, 작업 관리자 "커밋 크기"·Private WS, `Soak.ps1` 추세 | 누수, 프로세스별 분포 |
| 디스크·레지스트리 | Process Monitor | 유휴 쓰기, 예상 밖 접근 |
| 기동 | `Measure-Startup.ps1`(프로세스 시작 → `ui.firstFrame`), 로그의 단계별 타임스탬프 | 구간별 지연 |

### 11.3.2 병목 진단 의사결정 트리

```
증상: 유휴 CPU가 예산(0.3%) 초과
 ├─ 어느 프로세스인가?
 │   ├─ Host
 │   │   ├─ T-Input이 바쁨 → 고폴링 마우스 + 바탕화면 미가시? → 가림 시 등록 해제 로직 확인
 │   │   ├─ 타이머 깨어남 다수 → 헬스 체크·가림 폴링 주기, 디바운스 누락 확인
 │   │   └─ GC 빈발 → dotnet-counters 할당률 → 핫 경로 할당 제거
 │   ├─ 렌더러(레이어)
 │   │   ├─ rAF가 계속 돎 → RenderScheduler의 animations.active 누수(전환 종료 미해제)
 │   │   ├─ 1Hz 외 DOM 갱신 → 라벨 재배치 루프, 히트 영역 재발행 폭주
 │   │   └─ 타이머 → 60초 틱 중복 등록
 │   ├─ GPU 프로세스 → 숨은 연속 합성(CSS 애니메이션, will-change 남용, 앰비언트 on 여부)
 │   └─ 브라우저/유틸리티 프로세스 → 백그라운드 네트워킹·캐시 정리 → 브라우저 인자 검토
 └─ IPC 빈도 → ipc 통계(분당 메시지 수) → 예산(§8.4) 초과 메시지 유형 추적

증상: 상호작용 중 프레임 드랍(> 16.7ms)
 ├─ 스크립트 시간 큼 → 프레임 내 할당·라벨 배치·궤도 재생성 여부 → 스로틀/캐시
 ├─ GPU 시간 큼
 │   ├─ RT-A/RT-B가 매 프레임 재생성 → dirty 플래그 오설정(§6.8.3)
 │   ├─ 오버드로(글로우 스프라이트 과대) → 스프라이트 크기·수 감축
 │   └─ 해상도(4K) → 품질 등급 강등, 렌더 스케일 0.75
 └─ 합성 시간 큼 → DOM 레이어 수·크기, 백드롭 필터 사용 여부

증상: 메모리 예산 초과 / 증가 추세
 ├─ 렌더러 JS 힙 증가 → 힙 스냅샷 비교: 세그먼트 누적(타임 머신 데이터 미해제), 리스너 누수
 ├─ GPU 프로세스 → 텍스처·RT 미해제(프리셋 전환 반복 시), 컨텍스트 재생성 누수
 ├─ Host → 이벤트 구독 누수, 스냅샷 보존(히트 영역·아이콘 맵 이력)
 └─ 프로세스 수 증가 → 닫힌 설정 창 컨트롤러 미폐기, 패널 일시 중단 실패

증상: 콜드 스타트 지연
 ├─ WebView2 환경 생성이 지배 → 런타임 콜드 캐시(부팅 직후) → Host 초기화와 병렬화, 사전 생성 순서 조정
 ├─ 카탈로그 임포트 → 해시 일치 시 건너뛰는지 확인
 ├─ 시드 ATTACH·첫 조회 → immutable 모드, 필요한 세그먼트만 읽기
 └─ 데스크톱 탐지 대기(셸 미준비) → --autostart 지연 값

증상: 마우스가 미세하게 끊김(시스템 전체)
 └─ LL 훅 폴백 사용 중인가? → --diag input의 max 지연, GC 정지 상관 → Raw Input 복귀 또는 네이티브 심
```

## 11.4 장애 시나리오별 진단 로그와 복구 매뉴얼

### 11.4.1 구조화 로그 이벤트 사전

형식: CLEF(JSON 한 줄), 공통 필드 `@t`, `@l`, `evt`, `sid`(세션 ID, 무작위). 파일 `logs\orcussolarsystemwallpapermachine-YYYYMMDD.log`.

**구현(1.0.6)**: 실제로 기록하는 이벤트는 다음과 같다. 그 아래 표는 처음 계획이다.

| 묶음 | `evt` |
|---|---|
| 시작과 끝 | `app.start`, `app.stop`, `app.restored`, `app.start.fail`, `app.safeMode`, `app.crash`, `app.fail`, `task.unobserved`, `bus.handler.fail` |
| 레이어 | `layer.bind`, `layer.bind.fail`, `layer.degraded`, `layer.destroyed`, `layer.detach`, `layer.fault`, `layer.repair`, `layer.resize`, `layer.sleep`, `layer.stale`, `layer.static`, `shell.restart`, `icons.map`, `icons.fail`, `snapshot.save.fail` |
| 입력과 시점 | `input.on`, `input.off`(누름·뗌·처리 수), `input.lost`, `input.register.fail`, `hotkey`, `view.adjust` |
| 화면 | `ui.firstFrame`, `ui.error`, `ui.hang`, `ipc.reject`, `webview.fail`(이유, 종료 코드), `webview.start.fail`, `webview.suspend.fail`, `webview.call.fail`, `webview.capture.fail`, `webview.dumps.pruned`, `panel.open.fail`, `panel.prewarm.fail`, `settings.open.fail` |
| 정책과 설정 | `policy.state`, `settings.corrected`, `settings.rejected`, `autostart.set`, `autostart.fail`, `link.open`, `link.failed`, `link.rejected`, `time.discontinuity` |
| 자료 | `eph.fetch`, `eph.breaker`, `eph.validation.fail`, `eph.refresh.fail`, `catalog.import`, `cache.retention`, `cache.retention.fail`, `db.recovery` |
| 감시 프로그램 | `guardian.crash`, `guardian.fail`, `guardian.start.fail` |

| `evt` | 수준 | 주요 필드 |
|---|---|---|
| `app.start` / `app.stop` | Info | `version`, `osBuild`, `args`(스크러빙), `safeMode`, `recovered`, `exitCode` |
| `app.fail` / `bus.handler.fail` / `eph.refresh.fail` | Error | 예외(스크러빙) — 실행 실패 / 이벤트 구독자 오류 / 예약 갱신 오류 |
| `settings.corrected` | Warn | `keys`(규칙에 맞지 않아 기본값으로 되돌린 설정) |
| `layer.probe` | Info | `topology`, `variantTried`, `progmanExStyle`, `ms` |
| `layer.bind` / `layer.bind.fail` | Info/Warn | `topology`, `fallbackStep`(F1~F4), `monitors`, `pixelVerify`, `reason` |
| `layer.health.fail` | Warn | `invariant`(H1~H7), `repair`, `result` |
| `layer.rebind` | Info | `reason`(TaskbarCreated/ExplorerExited/LayerDestroyed/Health/Display), `attempt`, `ms` |
| `layer.conflict` | Warn | `foreignChildCount` |
| `layer.restore` | Info | `mode`(Graceful/Emergency/Guardian/StaleLock), `step`(redraw/spi), `pixelVerify` |
| `shell.taskbarCreated`, `shell.explorerExited` | Info | `explorerPidChanged` |
| `monitor.change` | Info | `added`, `removed`, `changed`, `mode` |
| `input.backend` | Info | `backend`, `reason`(default/fallback/selftestFail) |
| `input.stats` (5분 주기, Debug) | Debug | `events`, `drops`, `p50us`, `p99us`, `maxUs`, `gateRejects{G0..G5}` |
| `input.hook.reinstall` | Warn | `count`, `windowSec` |
| `icon.map.refresh` | Debug | `count`, `bands`, `ms`, `trigger`, `strategy` |
| `icon.map.fail` | Warn | `hresult`, `consecutive`, `downgradedTo` |
| `pointer.event` (Debug, 샘플링) | Debug | `kind`, `bodyId`, `state` |
| `panel.open` / `panel.close` | Info | `bodyId`, `mode`, `activated`, `reason`, `openMs` |
| `eph.fetch` | Info | `bodyId`, `outcome`, `http`, `rows`, `ms`, `attempt` |
| `eph.breaker` | Warn | `from`, `to`, `openMinutes` |
| `eph.source.switch` | Info | `bodyId`, `from`, `to`, `reason` |
| `eph.validation.fail` | Warn | `bodyId`, `check`(units/frame/grid/finite/version) |
| `time.discontinuity` | Info | `deltaSec`, `source`(timechange/monotonic/resume) |
| `policy.state` | Info | `from`, `to`, `reasons`(S1/S2/S3/occluded/battery/…) |
| `policy.deepsleep` | Info | `phase`(enter/exit), `ms` |
| `webview.create` / `webview.processFailed` | Info/Warn | `role`, `kind`, `exitCode`, `recovery` |
| `ipc.reject` | Warn | `role`, `type`, `reason`(origin/size/schema/role/rate) |
| `ui.error` | Warn/Error | `role`, `code`, `fatal`, `stackHash` |
| `catalog.import` | Info/Warn | `source`(core/user), `file`(이름만), `accepted`, `rejected`, `reasons` |
| `db.recovery` | Warn | `db`, `action`(recreated/restoredBackup) |
| `watchdog.stall` | Error | `thread`, `stallMs`, `action` |
| `guardian.restart` | Warn | `exitCode`, `crashCountWindow`, `safeMode` |

### 11.4.2 복구 매뉴얼

| 증상 | 원인 후보 | 진단 | 복구 절차 |
|---|---|---|---|
| 배경이 원래 Windows 배경 그대로(레이어 안 보임) | 바인딩 실패, 토폴로지 미지원, 타 배경화면 앱에 가려짐, 정책 숨김 | `--diag layer`의 `state`·`topology`·`H1~H7`. 로그 `layer.bind.fail`, `layer.conflict`, `policy.state` | ① 트레이 "바탕화면 복구" ② 타 라이브 배경화면 앱 종료 ③ "바탕 화면 배경 이미지 표시" 켜기 ④ Degraded가 지속되면 정적 스냅샷 모드 승인 |
| 종료 후에도 태양계 화면이 남음(잔상) | 비정상 종료, 복원 단계 실패 | `run\layer.lock` 존재 여부, `layer.restore` 로그 | ① `OrcusSolarSystemWallpaperMachine.App.exe --restore` ② 배포본의 `Restore-Desktop.cmd -ReapplyWallpaper` ③ 설정 → 개인 설정에서 배경 다시 선택 ④ Explorer 재시작 |
| Explorer 재시작 후 복구 안 됨 | `TaskbarCreated` 미수신, 셸 초기화 지연, 백오프 중 | `layer.rebind`·`shell.*` 로그, 상태 `WaitingShell`/`Backoff` | ① 30초 대기(백오프 상한) ② 트레이 "바탕화면 복구" ③ 앱 재시작 |
| 바탕화면 아이콘 조작이 이상함 | (설계상 발생 불가) 타 프로그램 영향 가능성 | 앱을 종료한 상태에서 재현되는지 확인. `--no-input`으로 기동해 비교 | ① 앱 종료로 재현 여부 판별 ② 재현 안 되면 `--diag input`·`--diag icons` 결과와 함께 결함 보고(K1 위반 = 최우선 결함) |
| 호버·클릭이 전혀 반응 없음 | 입력 백엔드 실패, 정책 중단, 히트 영역 미동기화, 수정자 키 설정 | `--diag input`의 `backend`·`state`·`gateRejects`, `--diag policy` | ① 트레이 "상호작용" 체크 확인, "게임 모드" 해제 ② 설정의 수정자 키 확인 ③ 앱 재시작 ④ `interaction.backend`를 반대 백엔드로 |
| 아이콘 위에서 툴팁이 뜸 / 빈 곳인데 안 뜸 | 아이콘 맵 낡음·보정 오차·구축 실패 | `--diag icons`의 `count`·`calib`·`lastRefresh`, `icon.map.fail` | ① 바탕화면 F5(새로 고침) 후 1초 ② 앱 재시작(보정 재수행) ③ `interaction.iconGuard = modifierOnly` |
| 패널이 열리지만 ESC가 안 먹음 | 패널이 활성화되지 않음(포그라운드 잠금) | `panel.open`의 `activated: false` | 설계상 허용 동작. 패널 안을 한 번 클릭하면 ESC 동작. 닫기는 ×·빈 바탕화면 클릭으로도 가능 |
| 위치가 틀려 보임 / 날짜가 이상함 | 시스템 시계 오류, 타임 머신 켜짐(SIM), 폴백 소스 | HUD의 SIM 배지·데이터 배지, `--diag ephem`, `time.discontinuity` | ① 트레이 "지금으로 복귀" ② Windows 시간 동기화 ③ 설정 → 데이터 → "지금 갱신" |
| 데이터 배지가 계속 "오프라인/근사" | 네트워크 차단, 브레이커 Open, 인증서 오류, 종량제 | `eph.fetch`·`eph.breaker`·`eph.validation.fail`, `fetch_audit_log` | ① 방화벽에서 `ssd.jpl.nasa.gov:443` 아웃바운드 허용 ② 프록시가 TLS를 가로채면 예외 처리(앱은 검증을 우회하지 않음) ③ 그대로 두어도 시드로 정밀 표시됨 |
| CPU/GPU 사용이 높음 | 앰비언트 on, rAF 누수, 4K 품질, 타임 머신 재생 중 | `policy.state`, 디버그 오버레이, §11.3.2 | ① 앰비언트 끔, FPS 상한 30 ② 품질 Low ③ 타임 머신 일시정지 ④ 로그 첨부 후 보고 |
| 게임 중 끊김·VRAM 부족 | 전체화면 미감지(창 모드 게임), GPU 해제 전 구간 | `policy.state`가 `Fullscreen`으로 갔는지 | ① 트레이 "게임 모드" 또는 "일시정지" ② `policy.deepSleepMinutes`를 1로 |
| 검은/빈 레이어 | 렌더러·GPU 프로세스 실패, WebGL 컨텍스트 손실 복구 실패, 런타임 문제 | `webview.processFailed`, `ui.error`(WEBGL_CONTEXT_LOST) | ① 자동 복구 대기(5초) ② 트레이 "바탕화면 복구" ③ 그래픽 드라이버·WebView2 런타임 업데이트 ④ 품질 Low |
| 기동 직후 반복 종료 → 안전 모드 | 크래시 루프(드라이버·런타임·DB 손상) | `run\crashes.json`, `dumps\`, `guardian.restart`, `db.recovery` | ① 안전 모드 알림의 "다시 시도" ② `data\cache.db` 삭제 ③ `WebView2\` 폴더 삭제 ④ 재설치 |
| 사용자 플러그인 천체가 안 보임 | 검증 실패, 데이터 대기, 프리셋 범위 밖 | 설정 → 카탈로그의 파일별 결과, `catalog.import` | ① 거부 사유대로 JSON 수정 ② "다시 읽기" ③ 프리셋을 심우주로 ④ 네트워크 연결 후 "지금 갱신" |
| 설정이 초기화됨 | `app.db` 손상 후 재생성 | `db.recovery` | `data\app.db.bak-*`가 있으면 앱 종료 후 교체 |
| 제거 후 잔여물 | 제거 중 프로세스 생존, 사용자 데이터 보존 선택 | 잔여물 검사 스크립트 | 배포본의 `Remove-OrcusSolarSystemWallpaperMachine.cmd -RemoveAutostart -RemoveData` |

진단 정보 수집: 트레이 "진단 정보 복사"는 `--diag all` 결과(개인정보 없음)를 클립보드에 넣는다. 결함 보고에는 이 JSON + 해당 일자 로그 파일을 첨부한다.

---

# 12. 부록: 오픈 이슈 및 향후 확장 로드맵

## 12.1 확장 로드맵

### v1.1 (v1.0 안정화 후, 데이터·옵션 중심)

| 항목 | 내용 | v1.0에 이미 깔린 기반 |
|---|---|---|
| 심우주 탐사선 코어 편입 | 보이저 1·2, 뉴호라이즌스, 파이어니어 10·11, 파커, 주노, 유로파 클리퍼, JUICE, 루시, 프시케 등 실제 궤적("trail") | 플러그인 카탈로그, 쌍곡선 전파, `orbitStyle: trail` |
| 주요 혜성 | 핼리 등 주기 혜성 + SBDB 질의로 "현재 밝은 혜성" 자동 목록, 꼬리 방향(반태양) 표현 | `kind: comet`, `q_au`/`tp_jd_tdb` 요소, 준포물선 해법 |
| 근지구 천체 실시간 접근 | CNEOS 근접 통과 API 연동, 내태양계 프리셋에 표시 | 스케줄러·브레이커·감사 로그 |
| 고리 확장 | 천왕성·해왕성·콰오아·카리클로 고리 | `ring_key`, 극 방향 |
| 타임 머신 범위 확장 | 기원전 3000 ~ 서기 3000 저정밀(JPL 장기 근사 요소의 보정항 사용) | `orbital_elements.term_b/c/s/f` 컬럼 |
| 천문 이벤트 알림 | 충·합·최대 이각·근일점 통과·행성 근접(각거리) — 트레이 알림과 HUD 배지 | `astro` 모듈의 이각·진행률 |
| 사용자 테마·텍스처 팩 | 팔레트·배경·텍스처 묶음을 폴더로 배포 | 사용자 텍스처 가상 호스트, 디자인 토큰 |
| ARM64, 자동 업데이트 | Windows on ARM 빌드, 서명된 업데이트 채널 | RID만 추가되는 구조 |
| 성능 강화 | 공유 버퍼 IPC, 네이티브 훅 심, KTX2 압축 텍스처 | §8.4, §4.3.2 |
| 추가 언어 | 일본어·중국어 | i18n 구조 |
| 지구 중심 뷰 | 지구를 중앙에 둔 궤적(역행 고리) 보기 | `center` 개념, 투영 분리 |

### v2.0 (신규 서브시스템)

| 항목 | 내용 |
|---|---|
| 실제 밤하늘 오버레이 | 관측지 위도·경도 기준 천구·별자리선·지평 좌표, 항성 카탈로그 동봉, "지금 하늘에서 어디에 보이나" |
| 식·엄폐·정렬 예측 | 일식·월식·행성 엄폐·다중 행성 정렬의 사전 계산과 알림, 식 진행 시각화 |
| 탐색 창 모드 | 바탕화면과 별개로 여는 일반 창에서 자유 3D 카메라(회전·줌·천체 추적) — 바탕화면 입력 제약(INV-1)에서 자유로움 |
| 위성계 상세 뷰 | 목성계·토성계·명왕성계 확대 뷰, 정밀 위성 천체력 |
| 역학 오버레이 | 라그랑주점, 힐 구, 공명 표시, 눈선·생명 가능 지대 |
| WebGPU 렌더러 | 입자 수 확대, 물리 기반 대기 산란 |
| 모니터별 다른 씬 | 모니터 1은 8행성, 모니터 2는 Kuiper+ 등 |
| 화면 보호기·잠금 화면 연계 | 같은 렌더러 재사용 |

## 12.2 결정 대기 항목 (기본 권장값 확정)

구현은 아래 **확정 기본값**으로 진행한다. 사용자가 다른 값을 원하면 해당 항목만 바꾸면 되도록 전부 설정·데이터·빌드 옵션으로 분리되어 있다.

| ID | 항목 | 확정 기본값 | 변경 시 영향 범위 |
|---|---|---|---|
| D-01 | 제품명·아이콘 | "Orcus SolarSystem WallpaperMachine"으로 확정(1.0.10). 빈칸을 쓸 수 없는 곳은 `OrcusSolarSystemWallpaperMachine`, 소문자만 쓰는 곳은 `orcussolarsystemwallpapermachine`. 실행 파일은 `OrcusSolarSystemWallpaperMachine.App.exe` | 다시 바꾸면 솔루션, 네임스페이스, 자료 폴더, 자동 시작 값, 설치 프로그램의 `AppId`까지 바뀐다 |
| D-02 | 다중 모니터 기본 모드 | `primary`(주 모니터만) | 설정 기본값 1개 |
| D-03 | 코드 서명 | 개인 사용 v1.0은 미서명 + SHA-256 공개. **공개 배포 전에는 서명 필수**(SmartScreen·AV 오탐 완화) | 빌드 스크립트 서명 단계 |
| D-04 | 앰비언트 모션 기본값 | `off`(완전 정지 화면, 전력 우선) | 설정 기본값 |
| D-05 | HUD 초 표시 | 끔(1.0.12). 켜면 매초 화면을 새로 그려 유휴 CPU 목표를 넘기 쉽다 | 설정 기본값 |
| D-06 | 자동 시작 | 설치 프로그램 체크박스 기본 선택, 포터블은 끔 | 설치 스크립트 |
| D-07 | 텍스처 출처 | NASA 공개 영상을 가공해 자체 아틀라스 제작. 실측 영상이 없는 천체는 절차적 표현 + 고지. 제3자 라이선스 텍스처는 `LICENSES.md` 고지 후에만 | 에셋 파이프라인 |
| D-08 | JPL 데이터 동봉(시드 DB) | **v0.1.0은 동봉하지 않음**(1.0.8). 첫 실행 뒤 현재 주변의 구간을 수신하고 그 전과 그 밖은 케플러. `build-seed`는 선택 도구로 유지한다. 뒤의 판에서 동봉하려면 JPL 데이터 이용 정책을 먼저 확인한다 | 설치본 구성만 |
| D-09 | User-Agent 연락처 | 비움. 공개 배포 시 프로젝트 URL 기입 | 빌드 상수 |
| D-10 | `LVM_HITTEST` 아이콘 가드 노출 | 설정 → 상호작용 → 고급에 경고 문구와 함께 노출, 기본 꺼짐 | UI 1곳 |
| D-11 | Guardian 빌드 형태 | Native AOT. 빌드 머신에 MSVC 링커가 없으면 R2R로 자동 대체 | 빌드 스크립트 |
| D-12 | 로그 보존 | 2MB × 5파일 롤링, 수준 Information | 설정 |
| D-13 | 패널 기본 형태 | `card`(플로팅 카드) | 설정 기본값 |
| D-14 | 호버의 포그라운드 요구 | 요구하지 않음(바탕화면이 커서 아래에 있으면 동작) | 설정 기본값 |
| D-15 | 거대 행성·명왕성의 Horizons 대상 | 계 질량중심(`5`~`9`) | 카탈로그 데이터 |
| D-16 | 딥슬립 진입 시간 | 전체화면 5분 | 설정 |
| D-17 | 기본 프리셋·뷰 | `planets8` + `topdown` | 설정 기본값 |

## 12.3 탈출구 (설계가 틀렸을 때 바꿀 수 있는 지점)

| 가정이 깨지는 경우 | 교체 지점 | 유지되는 것 |
|---|---|---|
| WebView2 메모리(유휴 약 255MB)를 수용할 수 없다 | 레이어 창 안의 렌더러만 Direct2D/D3D11 네이티브로 교체. 경계는 `IDesktopLayerHost`가 주는 레이어 HWND와 Host가 이미 보유한 상태(천체력·설정·히트 영역)이며, 씬·투영·스케일 코드(`src/ui/layer`)는 C#으로 이식해야 한다(추정 3~4주). 패널·설정은 WebView 유지(열 때만 메모리 사용) | 천체력 엔진, 입력 라우터, 레이어 매니저, 카탈로그, 스케일 매듭표(데이터), 패널·설정 UI |
| .NET Host의 입력 지연·메모리가 문제 | Host를 Rust(`windows-rs` + `webview2-com`)로 이식. IPC 계약과 UI는 그대로 | `contracts/`, `src/ui` 전체, `seed.db`, 카탈로그 |
| Explorer 자식 창 방식이 OS 업데이트로 막힘 | 정적 스냅샷 모드를 기본으로 승격(주기 갱신 배경화면 + 독립 패널 창) | 렌더러(숨김 WebView로 캡처), 패널, 천체력 |
| Raw Input이 특정 환경에서 동작하지 않음 | `IInputSource` 구현 교체(LL 훅, 네이티브 심) | 게이팅·FSM·히트테스트 |
| `IFolderView` 접근이 막힘 | `IIconGuard` 구현 교체(UIA, 수정자 키) | 나머지 입력 경로 |
| Horizons API 중단·변경 | `seed.db`를 넣은 판은 그것만으로 1900~2100 정밀 동작, 넣지 않은 v0.1.0은 케플러 근사로 동작. 갱신 소스는 `HorizonsClient`만 교체하면 된다(`EphemerisService`/`IEphemerisProvider` 뒤에 숨어 있음. 예: SPICE 커널 직접 읽기) | UI·보간·카탈로그 |

## 12.4 리스크 등록부 (요약)

| ID | 리스크 | 가능성 | 영향 | 대응 |
|---|---|---|---|---|
| RSK-01 | Windows 업데이트로 바탕화면 창 계층이 또 바뀜 | 중 | 높음 | 구조 기반 탐지, 헬스 체크, Degraded 상태, 정적 스냅샷 모드(§3.2.4), 탈출구 |
| RSK-02 | 교차 프로세스 부모-자식으로 Explorer 정지 전파 | 낮음 | 매우 높음 | INV-5, T-Layer 격리, Watchdog FailFast, Guardian |
| RSK-03 | 안티치트·AV 오탐 | 낮음~중 | 높음 | INV-1·INV-2, Raw Input 기본, 전체화면 시 해제, 수동 게임 모드, 오탐 신고 |
| RSK-04 | 아이콘 가드 부정확 | 중 | 낮음 | 보정·폴백 체인, 낡은 캐시 무해성(§4.6.3) |
| RSK-05 | Horizons API 형식·정책 변경 | 중 | 낮음 | 시드·케플러 폴백, 엄격 검증 후 폐기, 버전 검사 |
| RSK-06 | WebView2 런타임 업데이트 회귀 | 중 | 중 | 프로세스 실패 복구, 최소 버전 검사, 정적 폴백 화면 |
| RSK-07 | 메모리 예산 초과 | 중 | 중 | 지연 생성·일시 중단·딥슬립, 탈출구(네이티브 레이어 렌더러) |
| RSK-08 | 4K·혼합 DPI·내장 GPU 성능 | 중 | 중 | 품질 등급, 렌더 스케일, Per-Monitor 구조 |
| RSK-09 | 패널 포커스 획득 실패 | 높음 | 낮음 | 비활성 표시로도 완전 사용 가능하게 설계 |
| RSK-10 | 카탈로그·요소 수치 오류 | 중 | 중 | 출처 열 의무, 공표값 대조 도구, 골든 테스트, 불변식 테스트 |
| RSK-11 | 텍스처·데이터 라이선스 | 낮음 | 중 | 공개 영상 우선, 고지 파일, 절차적 대체 |
| RSK-12 | 1인 개발 일정 초과 | 중 | 중 | Phase 게이트. 범위 축소 순서: ① 서랍형 패널 ② 앰비언트 모션 ③ `LVM_HITTEST` 옵션 ④ `span` 모드 ⑤ 정적 스냅샷 모드(Degraded 안내만 남김) |

## 12.5 참고 자료

| 주제 | 자료 |
|---|---|
| Horizons API | JPL SSD/CNEOS API 문서 — `https://ssd-api.jpl.nasa.gov/doc/horizons.html` |
| 행성 근사 궤도요소 | JPL SSD "Approximate Positions of the Planets" — `https://ssd.jpl.nasa.gov/planets/approx_pos.html` |
| 소천체 데이터베이스 | JPL SBDB API — `https://ssd-api.jpl.nasa.gov/doc/sbdb.html` |
| WebView2 | Microsoft Learn — `https://learn.microsoft.com/microsoft-edge/webview2/` |
| 바탕화면 아이콘 위치(셸 자동화) | The Old New Thing, "Manipulating the positions of desktop icons" (2013-03-18) |
| Raw Input, 저수준 훅, 앱바, 전원 알림 | Microsoft Learn Win32 문서(`RegisterRawInputDevices`, `SetWindowsHookEx`, `SHAppBarMessage`, `RegisterPowerSettingNotification`) |
| 별자리 경계 | N. G. Roman (1987), "Identification of a Constellation from a Position" — CDS 카탈로그 VI/42 |
| 윤초 | IERS Bulletin C |
| 천문 알고리즘 | J. Meeus, *Astronomical Algorithms* (케플러 방정식, 달 이론, 세차) |

## 12.6 문서 개정 이력

| 버전 | 일자 | 내용 |
|---|---|---|
| 1.0.0 | 2026-12-26 | 최초 작성. Phase 0 착수 기준본 |
| 1.0.1 | 2026-12-26 | Phase 1 검증 결과 반영. 근사 요소의 중심(토성·천왕성·해왕성 = SSB)과 사용 구간(표 1은 1800~2050년, 2051~2100년은 Horizons 격자 → 표 2a+2b), 격자 간격 5종 변경과 시드 용량 재산정, 보간 검증 표본 수, 위성 15개, TNO 위성 7개의 위치 없음과 후보 4개의 제원 공란(nullable), `moons` 스키마 |
| 1.0.2 | 2026-12-26 | Phase 1 잔여 코어 구현 반영. 체크리스트 상태, 시계 추상화는 `TimeProvider`, 요청 간격·브레이커는 단조 시계, 조건에 막힌 갱신은 15분 뒤 재확인, 시계를 뒤로 돌린 경우의 갱신 조건과 일일 상한, 증분 정리의 전제 조건, 탐사 임무·별자리 데이터의 출처 규칙, 로그 이벤트 4종 추가. 계획에 범위가 없던 설정(`interaction.hoverDelayMs`, `layout.scale`, `policy.deepSleepMinutes`, `policy.batteryFpsCap`)은 `settings.schema.json`에 임시 범위를 두었고 해당 화면 단계에서 확정한다 |
| 1.0.3 | 2026-12-27 | 거리 기본값을 실제 선형으로, 천체 크기를 실제 상호 비율로 변경(ADR-008, §6.1.2, §6.5.1, §6.5.2). 확대·이동, 확대 구체(§7.1), WebGL2 본체 렌더러와 표면 지도(§6.7) 추가. 설정 `view.bodySize`, `layers.sunTrueSize` 추가 |
| 1.0.4 | 2026-12-27 | Phase 0 실측 반영. 레이어 창 생성 순서를 `SetParent` → `WS_EX_LAYERED`로 바로잡고 다시 그리기와 `supportedOS`를 필수로 명시(§3.1.2, §3.3, §3.5.1). 아이콘 위치의 자동 오프셋 보정과 UIA 핸들 규칙(§4.6.1). VRAM 목표를 WebView2 기본 비용을 포함한 유휴 320MB · 활성 384MB로, V-15 준비 시간을 새 프로필 600ms · 재실행 400ms로 조정(NFR-02, §8.1, V-15, V-16). 4K의 VRAM 목표는 실측 자료가 없어 삭제했고 재면서 정한다. GPU 업로드 뒤 디코딩 버퍼를 버리는 규칙(§8.3) |
| 1.0.5 | 2026-12-27 | Phase 2와 Phase 4 구현 반영. 상주 프로그램은 `OrcusSolarSystemWallpaperMachine.App.exe`(§9.1, §9.5.8). UI 스레드 하나와 공유 환경(§2.6), 배경 설정을 바꾸지 않는 폴백(§3.2.4), 쉬는 상태의 동작과 `MemoryUsageTargetLevel` 제외(§8.2, §8.3), 숨은 창 안의 WebView 표시 상태(§8.3), Guardian 시작 방식(ADR-011, §3.7.3). 원격 데스크톱에서는 그리지 않도록 변경. 체크리스트 상태를 갱신했고 실제 바탕화면 확인은 [PHASE2_4_RESULTS.md](PHASE2_4_RESULTS.md)의 절차로 남아 있다 |
| 1.0.6 | 2026-12-27 | Phase 5와 Phase 6 구현 반영. 시점 조절 모드와 고정한 채로 확대·이동(§1.5, §4.7.5), 설정 창·트레이·타임 머신·링크의 구현 범위(§7.2.3, §7.3, §8.5.4), 배터리와 딥슬립(§8.2, §8.3), 메모리 덤프를 기본으로 만들지 않는 정책(§2.6, §3.7.3, §8.5.6), 실제 로그 이벤트(§11.4.1), 시드 생성 명령과 용량(§5.5.2). 설치 프로그램 대신 포터블 ZIP(§10.7), 정적 스냅샷 모드·`Occluded`·Native AOT는 만들지 않음. 사용자가 V-02, V-03, V-05, V-10, V-13, V-14, V-17을 실제 바탕화면에서 확인했고 V-18은 남아 있다 |
| 1.0.7 | 2026-12-27 | 배포본이 바탕화면에 붙은 직후 죽던 문제 수정. 크기를 줄이는 규칙이 UI Automation에 필요한 파일까지 뺐다. 닿는 파일을 모두 남겨 배포본이 141MB가 됐다(§8.1). 아이콘 읽기 실패는 앱을 끝내지 않고 `icons.fail`로 남기며, 안전 모드로 시작하면 `app.safeMode`를 남긴다(§11.4.1) |
| 1.0.8 | 2026-12-27 | v0.1.0 배포 결정 반영. 전체 시드 DB를 배포본에 넣지 않음(ADR-007, §5.5.3, D-08), 설치 크기 목표를 120MB에서 150MB로 변경(§8.1). 시드가 없을 때 왜행성은 요소 한 벌로 계산하며 세레스의 오차가 최대 약 3.3°다. 콜드 스타트 목표 1.2초는 구간별 추정의 합(1.38~1.98초)보다 짧아 실측과 맞지 않으며, 배포본으로 열 번 잰 뒤 다시 정한다. 사용자가 고친 포터블 배포본의 실제 실행과 복원을 확인했다 |
| 1.0.9 | 2026-12-27 | v0.1.0에 설치 프로그램 추가(ADR-013, §10.7). v1.1로 미뤘던 항목을 당겼다. Inno Setup 7, 현재 사용자에게만 설치. 제거할 때 자료를 남기는 것이 기본이며, 자동 시작은 설치할 때 기본으로 켜고 다시 설치할 때는 지금 상태를 따른다. 실제 설치와 제거는 사용자 확인으로 남아 있다 |
| 1.0.10 | 2026-12-27 | 제품 이름을 Orcus SolarSystem WallpaperMachine(구 SystemBG)으로 확정하고 코드, 실행 파일, 자료와 설치 폴더, 자동 시작 값, 설치 프로그램, 문서를 모두 바꿈(D-01). 설치 프로그램의 `AppId`도 새로 발급했으므로 앞선 이름의 설치본과 이어지지 않는다. 설정과 자료도 옮기지 않는다. 새 설치 프로그램의 실제 설치, 업그레이드, 제거를 확인했다 |
| 1.0.11 | 2026-12-27 | 실제 바탕화면의 10분 측정을 반영해 Host의 USER 핸들 목표를 30에서 60으로 올림(§8.1). 실측은 45~47개이며 대부분 WebView2, .NET, Windows가 만든다. 24시간 증가 0은 그대로 둔다 |
| 1.0.12 | 2026-12-27 | v0.1.1 반영. HUD 시계는 글자가 바뀔 때만 다시 쓰고(ADR-014), 초 표시의 기본값을 끔으로 바꿈(D-05, §7.3). 0.1.0은 글자가 그대로여도 매초 다시 써서 화면을 새로 그렸고, 이것이 유휴 CPU의 가장 큰 몫이었다 |

Phase 0 결과로 `[V-nn]` 가정이 바뀌면 해당 절을 고치고 1.0.x로 올린다. Phase 종료 게이트마다 예산표(§8.1)의 "목표"를 실측값과 나란히 기록한다.

