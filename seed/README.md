# 시드 DB

`seed.db`는 네트워크 없이 쓰는 정밀 위치 표본(읽기 전용 SQLite)이다. 파일 자체는 저장소에 넣지 않는다.

지금 만들 수 있는 것은 테스트 픽스처를 묶은 작은 표본뿐이다. 네트워크를 쓰지 않는다.

```powershell
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe seed-sample   # seed\seed.sample.db
```

- 격자 표본은 2026년 말 전후 24~48개 시각, 궤도요소는 일부 에포크만 들어 있다.
- 이 구간 밖의 시각은 케플러 폴백으로 계산된다.
- 1900~2100년 전체 시드는 Horizons 대량 조회가 필요해 아직 만들지 않았다. 계획서 5장과 9장을 따른다.
