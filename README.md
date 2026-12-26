# System BG

태양계의 실제 위치를 보여 주는 Windows 배경화면. 전체 설계는 [구현 계획서](docs/IMPLEMENTATION_PLAN.md)에 있다.

지금은 1단계의 핵심만 있다: 천체 카탈로그, SQLite 저장소, JPL Horizons 클라이언트, 보간, 케플러 폴백. 화면은 아직 없다.

## 구성

| 폴더 | 내용 |
|---|---|
| `src/SystemBG.Core` | 결과 형식, 데이터 경로 |
| `src/SystemBG.Ephemeris` | 시각계, 케플러 전파, Horizons 클라이언트, Hermite 보간, 소스 선택 |
| `src/SystemBG.Data` | SQLite 마이그레이션, 저장소, 카탈로그 검증·가져오기 |
| `src/SystemBG.Host` | 실행 파일(현재는 진단 명령만) |
| `tools/CatalogBuilder` | 출처 자료에서 카탈로그와 테스트 픽스처 생성 |
| `catalog`, `contracts` | 생성된 카탈로그, 플러그인 예제, JSON 스키마 |

## 빌드와 테스트

.NET SDK 10.0.4xx가 필요하다. 저장소의 `.dotnet` 폴더에 SDK가 있으면 그것을 먼저 쓴다.

```powershell
.\build\build.ps1             # 복원, 빌드(경고는 오류), 테스트
.\build\build.ps1 -Coverage   # 커버리지 포함
```

테스트는 네트워크를 쓰지 않는다. Horizons 응답은 `tests/fixtures/horizons`에 저장된 실제 응답이다.

## 위치 확인

```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
$host_ = 'src\SystemBG.Host\bin\Release\net10.0-windows\SystemBG.exe'
& $host_ --diag ephem --portable                       # 현재 시각, 캐시 → 시드 → 케플러 순
& $host_ --diag ephem --portable --source kepler       # 오프라인 계산만
& $host_ --diag ephem --portable --refresh orcus       # Horizons 요청 1건으로 캐시 갱신
```

`--portable`은 데이터를 실행 파일 옆에 저장한다.

## 카탈로그 다시 만들기

수치는 손으로 고치지 않는다. JPL·NAIF·IANA 원문을 내려받아 추출하며, 필요한 파일은 스크립트 머리말에 적혀 있다.

```powershell
.\tools\CatalogBuilder\Extract-Sources.ps1 <원문 폴더>
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe verify-standish
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe build-catalog
```

출처를 확보하지 못한 값은 비워 둔다. 예를 들어 오르쿠스, 콰오아, 공공, 세드나의 반지름과 질량은 JPL 자료에 없어 비어 있다.
