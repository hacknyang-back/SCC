# Snap (스냅): 마스코트의 출처

| | |
|---|---|
| 원본 | HackNyang 홈페이지(https://hacknyang-back.github.io/)에서 스냅의 카드에 쓰는 그림 파일 `img/face/snap.webp`를 2026-12-26에 바꾸지 않고 그대로 받은 것: `docs/brand/snap-card.webp`. 홈페이지의 냥이 사무실 그림에서 잘라 낸 것이다 |
| 모습 | 분홍 헤드폰과 고글을 쓰고 카메라를 든 하얀 만화 고양이 |
| 만든 방법 | `python tools/brand_crop.py` (Pillow 필요). 카드 그림에는 홈페이지와 같은 굵기와 색의 테두리(산호색 `#ff6347`, 바깥 선 `#3b2519`)를 두른다. 얼굴 그림은 작게 보이므로 바깥 선 없이 산호색 테두리만 조금 굵게(지름의 6%) 두른다. 둘 다 바깥은 투명하다. 고양이를 다시 그리거나 색을 바꾸지 않았다 |
| 크기별 | 60px부터는 카드 그림 전체. 48px까지는 원본의 `(46, 0)-(262, 216)` 네모, 곧 귀와 헤드폰까지 머리 전체가 가운데 오게 얼굴을 가까이 잡은 그림. 트레이(16~32px)는 이 얼굴 그림이다 |
| 0.1.3 이전 | 검은 바이저를 쓴 은색 고양이 얼굴을 코드(`Theme/SnapArt.cs`)로 그렸다. 홈페이지와 제품의 고양이를 같게 하려고 그림 파일로 바꿨다 |

## 파일

| 파일 | 크기 | SHA-256 | 쓰는 곳 |
|---|---|---|---|
| `docs/brand/snap-card.webp` | 300×300 | `16cae9e54d1df7f90390f49cd9ceef7f1672bcf5e0a81b14c48e0b51b264f548` | 아래 모든 그림의 원본 |
| `src/HackNyang.SCC/Assets/snap.png` | 512×512, 카드 | `919dce7ff3db102d70a42bd9ed3184e009c9efef1fd78ef1607b52640e48c45c` | 첫 실행 안내, 설정의 정보, 세션의 빈 화면 (64px 이상) |
| `src/HackNyang.SCC/Assets/snap-face.png` | 192×192, 얼굴 | `63754c255b19ad8c7db00fc4d8a28de5c1279655a862c4b8fd71ede88f69298a` | 설정과 세션의 머리, 트레이 메뉴, 확인 창 (48px 이하) |
| `src/HackNyang.SCC/Assets/scc.ico` | 16~48 얼굴, 60~256 카드 | `db1bf026b10daf05004c716d529144c78a11bb15f12058bf116f6d4953e1e3ca` | 실행 파일, 창, 작업 표시줄, 트레이 |
| `docs/images/snap-128.png` | 128×128, 카드 | `fae1b04ede801df201829f865346e0c99b9cc185e33cb7a1513f4fa254c08fe9` | 소개용 |
| `docs/images/snap-512.png` | 512×512, 카드 | `919dce7ff3db102d70a42bd9ed3184e009c9efef1fd78ef1607b52640e48c45c` | 소개용 |
| `docs/images/hero.png` | 1280×480 | `0b3da464b85513aabb2c32dfabe315d427bfa1f9315e906cce888730cae1403f` | README 머리 그림. `HackNyang.SCC.exe --export-art 폴더`가 만든다 |

## 알아 둘 것

- `--export-art`는 `hero.png`와 함께 `snap-128.png`, `snap-512.png`도 Windows의 방식으로 다시 그린다. 그때는 `hero.png`만 가져오고, 두 그림은 `tools/brand_crop.py`가 만든 것을 둔다(위의 SHA-256은 그 파일의 값이다).
- 그림이 스스로 둥글고 테두리가 있다. 화면에서 바탕, 테두리, 그림자를 따로 두르지 않는다.
- 원본이 300×300px이라 512px 그림은 늘린 것이다.
- 이 그림은 코드의 라이선스(Apache-2.0)에 들어 있지 않다: [NOTICE](../../NOTICE).
