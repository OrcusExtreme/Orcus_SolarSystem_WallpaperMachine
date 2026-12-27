// 화면의 말. 한국어가 기본이고, Host가 host.hello와 host.settings.sync로 어느 말을 쓸지 알려 준다.
// 두 말의 열쇠는 같아야 한다(시험이 확인한다). {0}, {1}은 넣을 값의 자리다.

const KO = {
  unknown: '자료 미확인',
  approx: '약 {0}',

  'dur.dh': '{0}일 {1}시간', 'dur.d': '{0}일', 'dur.hm': '{0}시간 {1}분', 'dur.h': '{0}시간', 'dur.ms': '{0}분 {1}초', 'dur.m': '{0}분', 'dur.s': '{0}초',
  'per.y': '{0}년', 'per.d': '{0}일', 'per.h': '{0}시간', 'per.retro': '{0} (역행)',

  'law.linear': '실제 선형', 'law.piecewise': '가독성 압축', 'law.log': '로그 압축', 'law.power': '거듭제곱 압축',
  'hud.linear': '거리: {0} · 1 AU = {1}px · 확대 {2}×', 'hud.nonlinear': '거리: {0} (비선형) · 확대 {1}×',
  'hud.sizeExact': '행성 크기: 실제 1× · 작은 천체는 점으로 표시',
  'hud.sizeEarth': '행성 크기: 상호 비율 유지 · 지구 반지름 {0}px', 'hud.sizeFactor': '행성 크기: 상호 비율 유지 · 실제의 약 {0}배',
  'hud.live': '실시간', 'hud.sim': 'SIM', 'hud.loading': '위치 자료를 불러오는 중',
  'hud.sourceExact': '위치: JPL Horizons 자료', 'hud.sourceApprox': '위치: {0}개 중 {1}개는 궤도 요소로 계산한 근사값',
  'scene.trueSun': '행성과 같은 배율의 태양 (지구의 109배)', 'scene.name': '태양계 화면',

  'clock.am': '오전', 'clock.pm': '오후',

  'event.flyby': '근접 통과', 'event.orbiter': '궤도 진입', 'event.lander': '착륙', 'event.rover': '탐사차', 'event.sample_return': '시료 채취',
  'event.impact': '충돌', 'event.observation': '관측', 'event.planned': '예정',
  'source.horizons': 'JPL Horizons', 'source.seed': 'JPL Horizons (내장 자료)', 'source.kepler': '궤도 요소로 계산한 근사값',

  'tip.center': '태양계의 중심', 'tip.noPosition': '위치 자료 미확인', 'tip.approx': '근사', 'tip.precise': '정밀',
  'tip.overlap': '+{0}개 겹침 · 클릭하여 선택', 'tip.sunDistance': '태양 거리  {0}', 'tip.click': '클릭하면 상세 정보',
  'loupe.zoom': '확대', 'loupe.color': '색만 표현', 'loupe.light': '현재 태양광 방향으로 확대', 'loupe.artLight': '상상도 · 현재 태양광 방향',
  'loupe.art': '상상도', 'loupe.noSize': '{0} · 크기 자료 미확인(기본 표식)',

  'row.position': '현재 위치', 'row.loading': '불러오는 중', 'row.sunDistance': '태양 거리', 'row.sunLight': '태양빛 도달 시간',
  'row.earthDistance': '지구 거리', 'row.observer': '관측 기준점', 'row.earthLight': '지구까지 빛의 시간', 'row.speed': '속도 (태양 기준)',
  'row.xyz': '좌표 X, Y, Z', 'row.ecliptic': '황경 / 황위', 'row.constellation': '현재 별자리', 'row.elongation': '태양 이각', 'row.nearSun': '{0} (태양 근처라 관측 불리)',
  'row.moonOrbit': '궤도 반경', 'row.period': '공전 주기', 'row.elements': '궤도 요소', 'row.a': '궤도 긴반지름', 'row.e': '이심률', 'row.i': '궤도 경사각',
  'row.apsides': '근일점 / 원일점', 'row.node': '승교점 경도', 'row.argp': '근일점 인수', 'row.nextPerihelion': '다음 근일점', 'row.progress': '{0} (궤도의 {1} 진행)',
  'row.radius': '반지름', 'row.mass': '질량', 'row.density': '밀도', 'row.gravity': '표면 중력', 'row.rotation': '자전 주기', 'row.albedo': '반사율',
  'row.designation': '지정명', 'row.parent': '모천체', 'row.discovery': '발견', 'row.year': '{0}년', 'row.yearBy': '{0}년 · {1}',
  'row.source': '위치', 'row.solution': '궤도해', 'row.caution': '주의', 'row.schematic': '평균 궤도 요소로 계산한 도식적 위치',
  'row.surface': '표면', 'row.procedural': '절차적으로 그린 상상도', 'row.drawnSize': '화면 크기', 'row.marker': '자료가 없어 기본 표식으로 표시',
  'row.pole': '자전축', 'row.noPole': '자료가 없어 황도에 수직으로 그림',
  'sec.live': '실시간 위치', 'sec.about': '개요', 'sec.orbit': '궤도', 'sec.physical': '물리 제원', 'sec.moons': '위성 {0}개', 'sec.missions': '탐사', 'sec.source': '출처와 정확도',
  'panel.name': '천체 상세 정보', 'panel.title': 'Orcus SolarSystem WallpaperMachine 천체 정보', 'panel.close': '닫기', 'panel.closeTip': '닫기 (Esc)', 'panel.overlap': '겹친 천체',
  'panel.pin': '패널 고정', 'panel.pinTip': '고정: 바탕화면을 눌러도 닫히지 않음', 'panel.unpinTip': '고정 풀기',
  'link.open': '출처를 브라우저로 열기',

  'toast.settings.rejected': '설정을 바꾸지 못했습니다.', 'toast.link.rejected': '허용 목록에 없는 링크라 열지 않았습니다.', 'toast.link.failed': '브라우저를 열지 못했습니다.',

  // ── 조작 막대와 설정 창 ──
  'title.preview': 'Orcus SolarSystem WallpaperMachine 미리보기', 'title.layer': 'Orcus SolarSystem WallpaperMachine 바탕화면', 'title.settings': 'Orcus SolarSystem WallpaperMachine 설정',
  'preset.inner': '내태양계', 'preset.planets8': '8행성', 'preset.kuiper': '카이퍼대', 'preset.deep': '심우주',
  'mode.topdown': '탑다운', 'mode.tilt': '틸트', 'size.true': '실제 1× (점)',
  'choice.auto': '자동', 'choice.all': '모두', 'choice.none': '끔', 'choice.off': '끔', 'choice.on': '켬', 'choice.selected': '선택한 천체', 'choice.always': '항상',
  'group.presets': '거리 범위', 'group.laws': '거리 축척', 'group.modes': '시점', 'group.steps': '시간 이동', 'group.play': '재생', 'group.zoom': '확대',
  'ctl.innerLinear': '내태양계 선형', 'ctl.layers': '표시 항목', 'ctl.body': '천체', 'ctl.noBody': '선택 안 함', 'ctl.moon': '위성 {0}', 'ctl.bodySize': '행성 크기',
  'ctl.zoomOut': '축소', 'ctl.zoomOutTip': '축소 (−, 휠)', 'ctl.zoomIn': '확대', 'ctl.zoomInTip': '확대 (+, 휠)', 'ctl.fit': '맞춤', 'ctl.fitTip': '처음 크기로 (0)',
  'ctl.sunTrue': '실제 태양 비율 비교',
  'time.back': '거꾸로 재생', 'time.pause': '일시정지', 'time.play': '재생', 'time.speed': '속도', 'time.date': '날짜', 'time.clock': '시각', 'time.now': '지금',
  'time.nowLong': '현재 시각으로 돌아가기', 'time.year': '연도', 'time.fine': '±1년', 'time.day': '±1일', 'time.zone': '표시 시간대: {0}',
  'speed.1': '실시간', 'speed.60': '1분/초', 'speed.3600': '1시간/초', 'speed.86400': '1일/초', 'speed.604800': '1주/초', 'speed.2629800': '1개월/초', 'speed.31557600': '1년/초',
  'step.year-1': '−1년', 'step.month-1': '−1월', 'step.day-1': '−1일', 'step.day1': '+1일', 'step.month1': '+1월', 'step.year1': '+1년',

  'tab.view': '보기', 'tab.layers': '표시', 'tab.time': '시간', 'tab.input': '조작', 'tab.power': '성능·전력', 'tab.general': '일반', 'tab.about': '정보',
  'set.view.preset': '거리 범위', 'set.view.scaleLaw': '거리 축척', 'set.view.scaleLaw.note': '실제 선형은 1 AU의 길이가 어디서나 같고, 가독성 압축은 안쪽 행성을 벌려 보여 줍니다.',
  'set.view.mode': '시점', 'set.view.tiltElevationDeg': '틸트 각도', 'set.view.bodySize': '행성 크기', 'set.view.bodySize.note': '어느 값이든 행성끼리의 비율은 실제와 같습니다. 실제 1×는 거리와 같은 축척이라 대부분 점으로 보입니다.',
  'set.layers.sunTrueSize': '실제 태양 비율 비교', 'set.layers.sunTrueSize.note': '행성과 같은 배율로 키운 태양을 겹쳐 그립니다.', 'set.layout.scale': '화면에서 차지하는 크기',
  'set.layout.monitors': '모니터', 'mon.primary': '주 모니터만', 'mon.all': '모든 모니터', 'mon.span': '모두 이어서 하나로',
  'cam.title': '확대', 'cam.note': '바탕화면에서도 바꿀 수 있습니다. 조작 탭을 보십시오.', 'cam.reset': '시점 초기화', 'cam.adjust': '시점 조절 모드 시작', 'cam.adjusting': '시점 조절 모드 끝내기',
  'set.layers.dwarfPlanets': '왜소행성', 'set.layers.candidates': '왜소행성 후보', 'set.layers.orbits': '궤도선', 'set.layers.moons': '위성', 'set.layers.labels': '이름',
  'set.layers.asteroidBelt': '소행성대', 'set.layers.kuiperBelt': '카이퍼벨트', 'set.layers.beltNote': '띠는 범위에 다 들어오는 프리셋에서만 그립니다.', 'set.layers.grid': '거리 격자', 'set.layers.hud': '시각과 축척 문구',
  'set.render.palette': '궤도 색', 'pal.default': '천체의 색', 'pal.colorblind': '색각 이상 배려', 'set.render.palette.note': '서로 다른 색과 선 모양으로 나눕니다. 이름과 상세 정보는 그대로입니다.',
  'set.render.brightness': '배경 밝기', 'set.render.iconDim': '아이콘 뒤 어둡게', 'set.render.iconDim.note': '아이콘 글자가 잘 보이도록 아이콘 자리 뒤만 어둡게 합니다.', 'set.layout.iconAvoidance': '아이콘 피해 배치', 'avoid.bands': '피함', 'avoid.off': '피하지 않음',
  'set.time.simAutoReturn': '설정 창을 닫으면 현재 시각으로 돌아가기', 'set.display.timeZone': '시간대', 'tz.auto': 'Windows 설정', 'tz.kst': '한국 표준시 (KST)', 'tz.utc': '협정 세계시 (UTC)',
  'set.display.clockFormat': '시각 표시', 'clk.24h': '24시간', 'clk.12h': '12시간', 'set.display.showSeconds': '초 표시',
  'set.interaction.enabled': '바탕화면에서 천체 가리키기와 누르기', 'set.interaction.hoverDelayMs': '가리킨 뒤 설명이 뜨기까지', 'set.interaction.hoverRequiresDesktopForeground': '바탕화면이 활성일 때만 반응',
  'set.interaction.modifierKey': '함께 누를 키', 'key.none': '없음',
  'set.interaction.desktopZoom': '고정한 채 Shift+휠, 가운데 단추 끌기', 'set.interaction.desktopZoom.note': '빈 바탕화면에서만 동작합니다. Ctrl+휠(아이콘 크기)과 왼쪽 끌기(범위 선택)는 Windows가 그대로 씁니다.',
  'set.interaction.adjustHotkey': '시점 조절 모드 단축키', 'hot.failed': '다른 프로그램이 쓰고 있어 등록하지 못했습니다. 다른 단축키를 고르십시오.', 'hot.off': '화면이 쉬는 동안에는 등록하지 않습니다.',
  'adjust.help': '모드를 켜면 휠로 확대하고 왼쪽 단추로 끌어 옮깁니다. Esc, 완료 단추, 다른 창 누르기로 끝냅니다. 그동안 아이콘은 눌리지 않습니다.',
  'set.render.fpsCap': '초당 프레임 상한', 'fps.display': '모니터 주사율', 'set.render.fpsCap.note': '움직임이 없으면 새로 그리지 않습니다. 재생하거나 옮겨 갈 때만 쓰는 값입니다.',
  'set.policy.batteryFpsCap': '배터리로 쓸 때의 상한', 'set.policy.batteryFpsCap.note': 'Windows 배터리 절약 모드에서는 15로 낮추고 전환 효과를 끕니다.',
  'set.policy.fullscreenSuspend': '전체 화면 앱이 있으면 멈춤', 'set.policy.deepSleepMinutes': '딥슬립까지', 'set.policy.deepSleepMinutes.note': '쉬는 상태가 이만큼 이어지면 화면 구성 요소를 모두 내려 메모리를 돌려줍니다. 깨어날 때 1~2초 걸립니다. 0이면 쓰지 않습니다.',
  'set.general.language': '언어', 'lang.auto': 'Windows 설정', 'lang.ko': '한국어', 'lang.en': 'English',
  'set.general.autostart': 'Windows를 시작할 때 실행', 'auto.note': '켜면 현재 사용자의 시작 프로그램 목록(HKCU\\…\\Run)에 이 실행 파일을 등록하고, 끄면 지웁니다.',
  'auto.blocked': 'Windows 설정의 시작 앱에서 꺼 둔 상태입니다. 그곳에서 켜야 실행됩니다.', 'auto.moved': '다른 위치의 실행 파일이 등록돼 있습니다. 껐다 켜면 지금 위치로 바뀝니다.',
  'set.data.fetchEnabled': 'JPL에서 위치 자료 받기', 'set.data.meteredFetch': '데이터 통신 연결에서도 받기',
  'set.a11y.textScale': '글자 크기', 'set.a11y.highContrast': '고대비', 'set.a11y.reducedMotion': '움직임 줄이기',
  'about.version': '버전 {0}', 'about.status': '상태', 'about.sources': '자료의 출처', 'about.horizons': 'JPL Horizons 천체력', 'about.ssd': 'JPL 태양계 역학', 'about.nasa': 'NASA 태양계 탐사',
  'about.reset': '모든 설정을 기본값으로', 'about.resetAsk': '한 번 더 누르면 되돌립니다', 'unit.ms': '{0}ms', 'unit.min': '{0}분', 'unit.fps': '{0} FPS', 'unit.percent': '{0}%', 'unit.deg': '{0}°', 'unit.times': '{0}×', 'unit.off': '끔',
};

const EN = {
  unknown: 'No data',
  approx: '~{0}',

  'dur.dh': '{0} d {1} h', 'dur.d': '{0} d', 'dur.hm': '{0} h {1} min', 'dur.h': '{0} h', 'dur.ms': '{0} min {1} s', 'dur.m': '{0} min', 'dur.s': '{0} s',
  'per.y': '{0} yr', 'per.d': '{0} d', 'per.h': '{0} h', 'per.retro': '{0} (retrograde)',

  'law.linear': 'true linear', 'law.piecewise': 'compressed', 'law.log': 'logarithmic', 'law.power': 'power law',
  'hud.linear': 'Distance: {0} · 1 AU = {1}px · zoom {2}×', 'hud.nonlinear': 'Distance: {0} (not linear) · zoom {1}×',
  'hud.sizeExact': 'Planet size: true 1× · small bodies are dots',
  'hud.sizeEarth': 'Planet size: true ratios · Earth radius {0}px', 'hud.sizeFactor': 'Planet size: true ratios · about {0}× actual',
  'hud.live': 'LIVE', 'hud.sim': 'SIM', 'hud.loading': 'Loading positions',
  'hud.sourceExact': 'Positions: JPL Horizons', 'hud.sourceApprox': 'Positions: {1} of {0} approximated from orbital elements',
  'scene.trueSun': 'The Sun at the same scale as the planets (109 Earths)', 'scene.name': 'Solar system view',

  'clock.am': 'AM', 'clock.pm': 'PM',

  'event.flyby': 'Flyby', 'event.orbiter': 'Orbit insertion', 'event.lander': 'Landing', 'event.rover': 'Rover', 'event.sample_return': 'Sample return',
  'event.impact': 'Impact', 'event.observation': 'Observation', 'event.planned': 'Planned',
  'source.horizons': 'JPL Horizons', 'source.seed': 'JPL Horizons (bundled data)', 'source.kepler': 'Approximated from orbital elements',

  'tip.center': 'Center of the solar system', 'tip.noPosition': 'No position data', 'tip.approx': 'approx.', 'tip.precise': 'precise',
  'tip.overlap': '+{0} overlapping · click to choose', 'tip.sunDistance': 'From the Sun  {0}', 'tip.click': 'Click for details',
  'loupe.zoom': 'Enlarged', 'loupe.color': 'Color only', 'loupe.light': 'Enlarged, lit from the current Sun direction', 'loupe.artLight': 'Artist impression, current Sun direction',
  'loupe.art': 'Artist impression', 'loupe.noSize': '{0} · size unknown (default marker)',

  'row.position': 'Current position', 'row.loading': 'Loading', 'row.sunDistance': 'Distance from Sun', 'row.sunLight': 'Sunlight travel time',
  'row.earthDistance': 'Distance from Earth', 'row.observer': 'Observer', 'row.earthLight': 'Light time to Earth', 'row.speed': 'Speed (heliocentric)',
  'row.xyz': 'X, Y, Z', 'row.ecliptic': 'Ecliptic lon / lat', 'row.constellation': 'Constellation', 'row.elongation': 'Elongation', 'row.nearSun': '{0} (too close to the Sun)',
  'row.moonOrbit': 'Orbital radius', 'row.period': 'Orbital period', 'row.elements': 'Orbital elements', 'row.a': 'Semi-major axis', 'row.e': 'Eccentricity', 'row.i': 'Inclination',
  'row.apsides': 'Perihelion / aphelion', 'row.node': 'Ascending node', 'row.argp': 'Arg. of perihelion', 'row.nextPerihelion': 'Next perihelion', 'row.progress': '{0} ({1} of the orbit)',
  'row.radius': 'Radius', 'row.mass': 'Mass', 'row.density': 'Density', 'row.gravity': 'Surface gravity', 'row.rotation': 'Rotation period', 'row.albedo': 'Albedo',
  'row.designation': 'Designation', 'row.parent': 'Parent body', 'row.discovery': 'Discovered', 'row.year': '{0}', 'row.yearBy': '{0} · {1}',
  'row.source': 'Position', 'row.solution': 'Orbit solution', 'row.caution': 'Note', 'row.schematic': 'Schematic position from mean elements',
  'row.surface': 'Surface', 'row.procedural': 'Procedural artist impression', 'row.drawnSize': 'Drawn size', 'row.marker': 'Default marker, size unknown',
  'row.pole': 'Rotation axis', 'row.noPole': 'Unknown, drawn perpendicular to the ecliptic',
  'sec.live': 'Live position', 'sec.about': 'Overview', 'sec.orbit': 'Orbit', 'sec.physical': 'Physical data', 'sec.moons': 'Moons: {0}', 'sec.missions': 'Missions', 'sec.source': 'Sources and accuracy',
  'panel.name': 'Body details', 'panel.title': 'Orcus SolarSystem WallpaperMachine body details', 'panel.close': 'Close', 'panel.closeTip': 'Close (Esc)', 'panel.overlap': 'Overlapping bodies',
  'panel.pin': 'Pin panel', 'panel.pinTip': 'Pin: keep open when the desktop is clicked', 'panel.unpinTip': 'Unpin',
  'link.open': 'Open the source in a browser',

  'toast.settings.rejected': 'The setting could not be changed.', 'toast.link.rejected': 'The link is not on the allowed list, so it was not opened.', 'toast.link.failed': 'The browser could not be opened.',

  'title.preview': 'Orcus SolarSystem WallpaperMachine preview', 'title.layer': 'Orcus SolarSystem WallpaperMachine desktop', 'title.settings': 'Orcus SolarSystem WallpaperMachine settings',
  'preset.inner': 'Inner system', 'preset.planets8': 'Eight planets', 'preset.kuiper': 'Kuiper belt', 'preset.deep': 'Deep space',
  'mode.topdown': 'Top-down', 'mode.tilt': 'Tilted', 'size.true': 'True 1× (dots)',
  'choice.auto': 'Automatic', 'choice.all': 'All', 'choice.none': 'Off', 'choice.off': 'Off', 'choice.on': 'On', 'choice.selected': 'Selected body', 'choice.always': 'Always',
  'group.presets': 'Distance range', 'group.laws': 'Distance scale', 'group.modes': 'View', 'group.steps': 'Step in time', 'group.play': 'Playback', 'group.zoom': 'Zoom',
  'ctl.innerLinear': 'Inner, linear', 'ctl.layers': 'Layers', 'ctl.body': 'Body', 'ctl.noBody': 'None', 'ctl.moon': 'Moon: {0}', 'ctl.bodySize': 'Planet size',
  'ctl.zoomOut': 'Zoom out', 'ctl.zoomOutTip': 'Zoom out (−, wheel)', 'ctl.zoomIn': 'Zoom in', 'ctl.zoomInTip': 'Zoom in (+, wheel)', 'ctl.fit': 'Fit', 'ctl.fitTip': 'Original size (0)',
  'ctl.sunTrue': 'Compare true Sun size',
  'time.back': 'Play backward', 'time.pause': 'Pause', 'time.play': 'Play', 'time.speed': 'Speed', 'time.date': 'Date', 'time.clock': 'Time', 'time.now': 'Now',
  'time.nowLong': 'Return to the current time', 'time.year': 'Year', 'time.fine': '±1 year', 'time.day': '±1 day', 'time.zone': 'Time zone: {0}',
  'speed.1': 'Real time', 'speed.60': '1 min/s', 'speed.3600': '1 h/s', 'speed.86400': '1 day/s', 'speed.604800': '1 week/s', 'speed.2629800': '1 month/s', 'speed.31557600': '1 year/s',
  'step.year-1': '−1 yr', 'step.month-1': '−1 mo', 'step.day-1': '−1 d', 'step.day1': '+1 d', 'step.month1': '+1 mo', 'step.year1': '+1 yr',

  'tab.view': 'View', 'tab.layers': 'Layers', 'tab.time': 'Time', 'tab.input': 'Input', 'tab.power': 'Performance', 'tab.general': 'General', 'tab.about': 'About',
  'set.view.preset': 'Distance range', 'set.view.scaleLaw': 'Distance scale', 'set.view.scaleLaw.note': 'True linear keeps 1 AU the same length everywhere. Compressed spreads the inner planets apart.',
  'set.view.mode': 'View', 'set.view.tiltElevationDeg': 'Tilt angle', 'set.view.bodySize': 'Planet size', 'set.view.bodySize.note': 'Ratios between planets are always true. True 1× uses the distance scale, so most bodies become dots.',
  'set.layers.sunTrueSize': 'Compare true Sun size', 'set.layers.sunTrueSize.note': 'Overlays the Sun enlarged by the same factor as the planets.', 'set.layout.scale': 'Size on the desktop',
  'set.layout.monitors': 'Monitors', 'mon.primary': 'Primary only', 'mon.all': 'Every monitor', 'mon.span': 'One view across all',
  'cam.title': 'Zoom', 'cam.note': 'You can also change this on the desktop. See the Input tab.', 'cam.reset': 'Reset view', 'cam.adjust': 'Start view adjust mode', 'cam.adjusting': 'End view adjust mode',
  'set.layers.dwarfPlanets': 'Dwarf planets', 'set.layers.candidates': 'Dwarf planet candidates', 'set.layers.orbits': 'Orbits', 'set.layers.moons': 'Moons', 'set.layers.labels': 'Names',
  'set.layers.asteroidBelt': 'Asteroid belt', 'set.layers.kuiperBelt': 'Kuiper belt', 'set.layers.beltNote': 'Belts are drawn only in ranges that contain them completely.', 'set.layers.grid': 'Distance grid', 'set.layers.hud': 'Time and scale text',
  'set.render.palette': 'Orbit colors', 'pal.default': 'Body colors', 'pal.colorblind': 'Color-blind friendly', 'set.render.palette.note': 'Uses distinct colors and dash patterns. Names and details stay the same.',
  'set.render.brightness': 'Background brightness', 'set.render.iconDim': 'Dim behind icons', 'set.render.iconDim.note': 'Darkens only the area behind icons so their names stay readable.', 'set.layout.iconAvoidance': 'Placement around icons', 'avoid.bands': 'Avoid icons', 'avoid.off': 'Ignore icons',
  'set.time.simAutoReturn': 'Return to the current time when this window closes', 'set.display.timeZone': 'Time zone', 'tz.auto': 'Windows setting', 'tz.kst': 'Korea Standard Time (KST)', 'tz.utc': 'Coordinated Universal Time (UTC)',
  'set.display.clockFormat': 'Clock', 'clk.24h': '24-hour', 'clk.12h': '12-hour', 'set.display.showSeconds': 'Show seconds',
  'set.interaction.enabled': 'Point at and click bodies on the desktop', 'set.interaction.hoverDelayMs': 'Delay before the tooltip', 'set.interaction.hoverRequiresDesktopForeground': 'React only when the desktop is active',
  'set.interaction.modifierKey': 'Key to hold', 'key.none': 'None',
  'set.interaction.desktopZoom': 'Shift+wheel and middle-button drag on the desktop', 'set.interaction.desktopZoom.note': 'Works only on empty desktop. Ctrl+wheel (icon size) and left drag (selection) stay with Windows.',
  'set.interaction.adjustHotkey': 'View adjust mode shortcut', 'hot.failed': 'Another program uses this shortcut. Choose a different one.', 'hot.off': 'Not registered while the view is resting.',
  'adjust.help': 'In this mode the wheel zooms and the left button drags the view. Press Esc, Done, or click another window to finish. Icons cannot be clicked meanwhile.',
  'set.render.fpsCap': 'Frame rate limit', 'fps.display': 'Display refresh rate', 'set.render.fpsCap.note': 'Nothing is redrawn while nothing moves. This applies to playback and transitions.',
  'set.policy.batteryFpsCap': 'Limit on battery', 'set.policy.batteryFpsCap.note': 'Windows battery saver lowers it to 15 and turns transitions off.',
  'set.policy.fullscreenSuspend': 'Pause for full-screen apps', 'set.policy.deepSleepMinutes': 'Deep sleep after', 'set.policy.deepSleepMinutes.note': 'After resting this long, all page components are unloaded to free memory. Waking takes 1–2 seconds. 0 turns it off.',
  'set.general.language': 'Language', 'lang.auto': 'Windows setting', 'lang.ko': '한국어', 'lang.en': 'English',
  'set.general.autostart': 'Start with Windows', 'auto.note': 'On adds this program to the current user\'s startup list (HKCU\\…\\Run). Off removes it.',
  'auto.blocked': 'Turned off under Startup apps in Windows Settings. Turn it on there.', 'auto.moved': 'A copy in another folder is registered. Turn this off and on to use the current one.',
  'set.data.fetchEnabled': 'Download positions from JPL', 'set.data.meteredFetch': 'Also on metered connections',
  'set.a11y.textScale': 'Text size', 'set.a11y.highContrast': 'High contrast', 'set.a11y.reducedMotion': 'Reduce motion',
  'about.version': 'Version {0}', 'about.status': 'Status', 'about.sources': 'Data sources', 'about.horizons': 'JPL Horizons ephemerides', 'about.ssd': 'JPL Solar System Dynamics', 'about.nasa': 'NASA solar system exploration',
  'about.reset': 'Restore all defaults', 'about.resetAsk': 'Press again to restore', 'unit.ms': '{0} ms', 'unit.min': '{0} min', 'unit.fps': '{0} FPS', 'unit.percent': '{0}%', 'unit.deg': '{0}°', 'unit.times': '{0}×', 'unit.off': 'Off',
};

export const TEXTS = { ko: KO, en: EN };

let locale = 'ko';

/** 값이 없다는 말. 표시용 문자열과 비교하는 곳이 많아 말이 바뀌면 함께 바뀌는 값으로 내보낸다. */
export let UNKNOWN = KO.unknown;

export const getLocale = () => locale;

/** @returns 말이 실제로 바뀌었으면 true */
export function setLocale(next) {
  const chosen = Object.hasOwn(TEXTS, next) ? next : 'ko', changed = chosen !== locale;
  locale = chosen;
  UNKNOWN = TEXTS[locale].unknown;
  return changed;
}

export function t(key, ...args) {
  const text = TEXTS[locale][key] ?? key;
  return args.length === 0 ? text : text.replace(/\{(\d)\}/g, (_, i) => String(args[Number(i)]));
}

export const has = key => Object.hasOwn(TEXTS[locale], key);

export const nameOf = body => (locale === 'en' ? body.nameEn : body.nameKo);
/** 이름 옆에 작게 적는 다른 이름. 영어 화면에는 적지 않는다. */
export const otherNameOf = body => (locale === 'en' ? '' : body.nameEn);
export const fullNameOf = body => (locale === 'en' ? body.nameEn : `${body.nameKo} (${body.nameEn})`);
/** 분류, 설명, 배지 {classLabel, summary, badges} */
export const textOf = body => (locale === 'en' ? body.en : body);
