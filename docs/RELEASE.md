# StudyMeter 릴리스

GitHub Releases의 최신 정식 릴리스가 업데이트 채널입니다. 테스트용 빌드는 최신 정식 릴리스로 지정하지 않습니다. SwiftUI 앱은 Sparkle을 통해 6시간 간격으로 확인하며 절전, 오프라인, 권한 상태에 따라 설치 시점이 달라집니다.

1. 배포용 Mac에서 변경 사항을 검토하고 build.sh의 CFBundleVersion을 이전보다 큰 정수로, CFBundleShortVersionString을 새 버전으로 수정합니다. 앱 식별자와 업데이트 공개 키는 유지합니다.
2. `./test.sh`와 `python3 MCP/test_mcp.py`를 실행합니다. 로컬에서 `node Cloud/test.mjs`와 `node Cloud/rooms-test.mjs`를 실행합니다. 스터디방을 처음 배포할 때는 아래 [서버 전환 절차](#스터디방-서버-전환)를 앱 공개 전에 마칩니다.
3. 정식 클라이언트 설정을 준비하고 `./build.sh`를 실행합니다. 사용자 기록, 개인용 보정 정보, 사용자 기본값은 릴리스에 포함하지 않습니다.
4. 변경 사항을 검토하고 커밋한 뒤 main에 반영합니다. 배포용 Mac에서 `./package.sh`를 실행해 키체인의 배포 키로 ZIP 파일과 appcast.xml을 서명합니다. 서명이 맞지 않으면 공개하지 않습니다.
5. GitHub에서 같은 커밋을 대상으로 새 태그를 사용해 드래프트 릴리스를 만듭니다. 서명 이후 내용을 바꾸지 말고 두 파일을 함께 업로드해 검증한 후 정식 릴리스로 공개합니다.

```sh
VERSION=$(plutil -extract CFBundleShortVersionString raw -o - build/StudyMeter.app/Contents/Info.plist)
OUT=$(cat build/package-location)
gh release create "v$VERSION" "$OUT/StudyMeter.zip" "$OUT/appcast.xml" --draft --target "$(git rev-parse HEAD)" --title "StudyMeter $VERSION" --generate-notes
gh release edit "v$VERSION" --draft=false --latest
```

6. 최신 릴리스의 두 파일을 다시 받아 기존 서명 파일과 같은지 확인합니다. 이전 버전의 업데이트 확인 메뉴에서 새 버전이 정상 인식되는지 점검합니다.

배포 키는 개발용 Mac의 키체인에서 관리합니다. 키체인 항목명은 local.studymeter.release.v1입니다. 개인 키를 저장소나 배포본에 넣지 않습니다. 서명 체계를 변경할 때는 [Sparkle의 키 교체 안내](https://sparkle-project.org/documentation/)를 확인하세요.

## 스터디방 서버 전환

1. `npm install --prefix build/dbtest --ignore-scripts @electric-sql/pglite@0.6.1`로 로컬 PostgreSQL 테스트를 준비합니다. 두 테스트에서 이전 버전 호환, 새 설치, 반복 적용, 공유 범위, 정원과 초대 권한, 중복 알림 방지를 확인합니다. `./cloudtest.sh --build-only`로 실제 계정 생성 없이 연결 테스트를 빌드할 수 있습니다.
2. 새 서버에는 `Cloud/meter.sql`을 적용합니다. 기존 2.1.5 서버에는 `Cloud/upgrade-rooms.sql`만 적용합니다. 2.1.4 서버라면 먼저 `Cloud/upgrade-sync.sql`로 2.1.5까지 올립니다. 기존 함수와 예상 버전이 다르면 업그레이드가 중단됩니다. 이때는 원본과 배포된 함수의 차이를 검토합니다.
3. `public.meter_action(text,jsonb)`의 기존 권한과 개인별 비공개 Realtime 채널을 유지합니다. 새 앱은 모든 요청에 `"rooms":"1"`을 보냅니다. 전체 응답에서 `me`와 `rooms`를 확인하고, 참여자가 없는 계정에도 빈 배열이 오는지 확인합니다. 공부 상태 변경 시에는 멤버별로 한 번만 변경을 알리고 해당 멤버만 다시 조회합니다. 방 구성이나 초대 권한이 바뀌면 전체 목록을 다시 받습니다.
4. 실제 서버의 연결까지 확인할 때는 `./cloudtest.sh --live`를 사용합니다. 임시 익명 계정 두 개로 이전 버전의 연결, 방 만들기, 코드 확인과 참여, 실시간 상태 변경, 초대 제한과 나가기를 점검합니다. 실행 후 테스트용 프로필과 방은 정리되며 Supabase Auth의 익명 사용자 항목은 남습니다.
5. 릴리스 노트에는 기존 사용자도 같은 방으로 다시 초대해야 한다고 알립니다. 서버 스크립트는 기존 친구 관계를 보존합니다. 한 사람이 새 앱으로 처음 동기화하면 해당 계정의 일대일 공유가 양쪽에서 종료되고 이전 초대 코드와 해당 계정의 기존 공유 요약이 지워집니다. 두 사람 모두 기존 앱을 사용하는 동안에는 이전 방식이 유지됩니다. 전환한 계정은 앱만 이전 버전으로 되돌려도 일대일 공유가 다시 켜지지 않습니다. 개인 공부 기록은 이 절차의 영향을 받지 않습니다.
