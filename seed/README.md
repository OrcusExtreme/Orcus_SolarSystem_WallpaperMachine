# 시드 DB

`seed.db`는 네트워크 없이 쓰는 정밀 위치 표본(읽기 전용 SQLite)이다. 파일은 저장소에 넣지 않으며 **v0.1.0 배포본에도 들어 있지 않다.** 없어도 앱은 동작한다. 현재 앞뒤의 구간은 Horizons에서 받아 쓰고, 그 밖의 시각은 케플러 근사로 계산해 "근사"라고 표시한다. 근사의 오차는 [배포 점검표](../docs/RELEASE_CHECKLIST.md#시드-db)에 있다.

아래 명령은 1900~2100년을 모두 정밀한 위치로 보고 싶을 때만 쓰는 선택 도구다.

## 1900~2100년 전체 시드 만들기

JPL Horizons에 요청 150건을 보낸다. 먼저 `--dry-run`으로 확인한다.

```powershell
.\.dotnet\dotnet.exe build tools\CatalogBuilder -c Release
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
$builder = 'tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe'
& $builder build-seed --dry-run          # 요청을 보내지 않고 행 수, 요청 수, 용량만 표시
& $builder build-seed --bodies orcus     # 요청 2건으로 먼저 시험(결과는 artifacts\seed\partial.db)
& $builder build-seed                    # 전체. 결과는 seed\seed.db
```

| 항목 | 값 |
|---|---|
| 크기 | 253,316행, 원시 자료 12.2MB, `seed.db` 약 13.1MB |
| 받는 양 | 약 50MB. 응답 원문을 `artifacts\seed`에 남긴다 |
| 속도 | 한 번에 1건, 2초 이상 간격, 분당 20건, 하루 200건. 최소 8분이고 서버의 응답 시간이 더해진다 |
| 범위 | 1900-01-01~2100-12-31. 달은 2025~2029년만이고 그 밖은 저정밀 달 이론을 쓴다 |

- 멈추거나 끊겨도 같은 명령을 다시 실행하면 받은 곳부터 이어진다. Ctrl+C로 멈춰도 된다.
- 하루 상한은 여러 번 나눠 실행해도 함께 센다.
- 종료 코드: 0 완료, 1 서버가 거절한 요청이 있음, 2 잘못된 옵션, 3 멈춤(다시 실행하면 이어짐).
- 옆에 생기는 `seed.json`에는 전체 시드인지와 SHA-256이 적힌다. 배포 스크립트에 `-IncludeSeed`를 주면 이 값이 맞는 전체 시드만 넣는다.

공개 배포에 넣기 전에 JPL의 자료 이용 정책을 다시 확인한다(계획서 D-08).

## 작은 표본

테스트 픽스처를 묶는다. 네트워크를 쓰지 않는다.

```powershell
& $builder seed-sample   # seed\seed.sample.db. 2026년 말 전후 24~48개 시각뿐이다
```
