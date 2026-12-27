# 외부 이미지 출처와 라이선스

앱이 함께 배포하는 표면 지도와 고리 그림의 출처, 라이선스, 가공 내용이다. 확인일은 2026-12-27이다.

- 파일 위치: `src/ui/textures/` (20개, 합계 2,243,632바이트 = 2.14MB, 상한 40MB)
- 형식: 등장방형 투영. 경도 0°가 가운데, 동쪽이 오른쪽, 북쪽이 위. JPEG 품질 86, 고리만 PNG
- 다시 만들기: 원본을 한 폴더에 받아 두고 `.\tools\CatalogBuilder\Build-Textures.ps1 <원본 폴더>`

## 1. Solar System Scope (CC BY 4.0)

- 제작: Solar System Scope
- 원출처: https://www.solarsystemscope.com/textures/
- 라이선스: Creative Commons Attribution 4.0 International, https://creativecommons.org/licenses/by/4.0/
- 근거: 원출처 페이지의 "Distributed under Attribution 4.0 International license", "You may use, adapt, and share these textures for any purpose, even commercially."
- 받은 곳: 원출처 서버가 내려받기 연결을 끊어 위키미디어 공용에 같은 라이선스로 올라온 2K 파일을 썼다. 주소는 `https://upload.wikimedia.org/wikipedia/commons/` 뒤에 아래 경로를 붙인 것이다.
- 이 자료는 NASA의 고도와 영상 자료를 바탕으로 제작자가 색을 보정한 그림이다. 과학 측정용이 아니다.

| 파일 | 크기 | 바이트 | 받은 경로 | 가공 |
|---|---|---:|---|---|
| `sun.jpg` | 1024×512 | 122,669 | `c/cb/Solarsystemscope_texture_2k_sun.jpg` | 축소 |
| `mercury.jpg` | 1024×512 | 121,395 | `9/92/Solarsystemscope_texture_2k_mercury.jpg` | 축소 |
| `venus.jpg` | 1024×512 | 39,466 | `6/63/Solarsystemscope_texture_2k_venus_atmosphere.jpg` | 축소. 지표가 아니라 구름층 |
| `earth.jpg` | 2048×1024 | 237,649 | `c/c3/Solarsystemscope_texture_2k_earth_daymap.jpg` | 다시 압축 |
| `earth_night.jpg` | 1024×512 | 34,788 | `2/2f/Solarsystemscope_texture_2k_earth_nightmap.jpg` | 축소 |
| `earth_clouds.jpg` | 1024×512 | 166,507 | `e/ed/Solarsystemscope_texture_2k_earth_clouds.jpg` | 축소. 실시간 구름이 아님 |
| `mars.jpg` | 2048×1024 | 349,189 | `4/46/Solarsystemscope_texture_2k_mars.jpg` | 다시 압축 |
| `jupiter.jpg` | 2048×1024 | 255,599 | `b/be/Solarsystemscope_texture_2k_jupiter.jpg` | 다시 압축 |
| `saturn.jpg` | 1024×512 | 36,457 | `e/ea/Solarsystemscope_texture_2k_saturn.jpg` | 축소 |
| `saturn_ring.png` | 1024×1 | 3,337 | `7/7d/Solarsystemscope_texture_2k_saturn_ring_alpha.png` | 반지름 방향 한 줄로 축소 |
| `uranus.jpg` | 1024×512 | 14,907 | `9/95/Solarsystemscope_texture_2k_uranus.jpg` | 축소 |
| `neptune.jpg` | 1024×512 | 22,280 | `1/1e/Solarsystemscope_texture_2k_neptune.jpg` | 축소 |

같은 묶음에 있는 세레스, 하우메아, 마케마케, 에리스의 `fictional` 지도는 실제 관측이 아니어서 쓰지 않는다.

## 2. NASA (미국 저작권 대상 아님)

| 파일 | 크기 | 바이트 | 원출처와 URL | 표기 | 가공 |
|---|---|---:|---|---|---|
| `moon.jpg` | 1024×512 | 117,165 | CGI Moon Kit, https://science.nasa.gov/svs/cgi-moon-kit (파일 https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_2k.jpg) | NASA's Scientific Visualization Studio, Ernie Wright. 자료: LRO LROC | 축소 |

- 근거: NASA 이미지 안내(https://www.nasa.gov/nasa-brand-center/images-and-media/)의 "generally are not subject to copyright in the United States", "NASA should be acknowledged as the source of the material."
- 같은 안내에 따라 NASA의 로고와 휘장은 쓰지 않고, NASA가 이 앱을 보증하는 것처럼 표시하지 않는다.

## 3. USGS 천체지질학 센터의 탐사선 모자이크 (퍼블릭 도메인)

모두 USGS 지도 서버의 WMS로 받았다. 주소는 `https://planetarymaps.usgs.gov/cgi-bin/mapserv?map=/maps/<경로>_simp_cyl.map`이고, GetMap 요청(EPSG:4326, −180~180°, 2048×1024)을 썼다.

| 파일 | 크기 | 바이트 | 경로와 레이어 | 표기 | 가공 |
|---|---|---:|---|---|---|
| `io.jpg` | 1024×512 | 101,927 | `jupiter/io`, `SSI_VGR_color` | NASA/JPL, USGS (갈릴레오 SSI, 보이저) | 축소 |
| `europa.jpg` | 1024×512 | 124,901 | `jupiter/europa`, `GALILEO_VOYAGER` | NASA/JPL, USGS | 축소, 빈 곳 채움, 색 입힘 |
| `ganymede.jpg` | 1024×512 | 114,874 | `jupiter/ganymede`, `GALILEO_VOYAGER` | NASA/JPL, USGS | 축소, 빈 곳 채움, 색 입힘 |
| `callisto.jpg` | 1024×512 | 117,104 | `jupiter/callisto`, `GALILEO_VOYAGER` | NASA/JPL, USGS | 축소, 빈 곳 채움, 색 입힘 |
| `triton.jpg` | 1024×512 | 67,675 | `neptune/triton`, `TRITON_VOYAGER2` | NASA/JPL, Paul Schenk (LPI), USGS | 축소, 빈 곳 채움, 색 입힘 |
| `pluto.jpg` | 1024×512 | 110,385 | `pluto/pluto`, `NEWHORIZONS_PLUTO_MOSAIC` | NASA, JHUAPL, SwRI, LPI, USGS | 축소, 빈 곳 채움, 색 입힘 |
| `charon.jpg` | 1024×512 | 85,358 | `pluto/charon`, `NEWHORIZONS_CHARON_MOSAIC` | NASA, JHUAPL, SwRI, LPI, USGS | 축소, 빈 곳 채움, 색 입힘 |

- 근거: USGS 저작권 안내(https://www.usgs.gov/information-policies-and-instructions/copyrights-and-credits)의 "USGS-authored or produced data and information are considered to be in the U.S. Public Domain."
- **빈 곳 채움**: 탐사선이 찍지 못한 지역(명왕성, 카론, 트리톤의 한쪽 극과 그 주변 등)은 가장자리 밝기에서 평균 밝기로 이어지게 채웠다. 채운 곳은 실제 지형이 아니다.
- **색 입힘**: 흑백 모자이크에 카탈로그의 대표색을 곱했다. 지역별 실제 색 차이는 나타나지 않는다.
- 명왕성 지도의 USGS 제품 상세 페이지는 접속이 거부되어(403) 읽지 못했다. 위 정책과 서버의 레이어 정보로 판단했다.

## 4. 지도를 쓰지 않은 천체

나머지 천체는 앱이 실행 중에 무늬를 만들어 그린다([noise.js](../src/ui/js/core/noise.js)). 화면에는 "상상도"라고 적는다.

| 천체 | 이유 |
|---|---|
| 오르쿠스, 콰오아, 공공, 세드나, 에리스, 하우메아, 마케마케와 그 위성 | 표면을 구분해 찍은 영상이 없다 |
| 세레스 | 돈(Dawn) 모자이크는 DLR 공동 저작이라 재배포 조건이 분명하지 않다 |
| 타이탄 | 공개된 전역 지도는 근적외선으로 본 지표라 눈에 보이는 모습(연무)과 다르다 |

지도 파일을 읽지 못한 경우에도 같은 방식으로 대신 그린다.

## 5. 그림이 아닌 수치의 출처

| 내용 | 출처 |
|---|---|
| 자전축, 본초 자오선, 자전 속도, 편평도 | NAIF `pck00011.tpc` (IAU WGCCRE 2015), https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/ |
| 토성 고리의 반지름 | NSSDCA, https://nssdc.gsfc.nasa.gov/planetary/factsheet/satringfact.html |
| 천왕성 고리의 반지름과 광학 깊이 | NSSDCA, https://nssdc.gsfc.nasa.gov/planetary/factsheet/uranringfact.html |
