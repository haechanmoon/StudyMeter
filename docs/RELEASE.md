# StudyMeter 릴리스

GitHub Releases의 최신 정식 릴리스가 업데이트 채널입니다. 테스트용 빌드는 최신 정식 릴리스로 지정하지 않습니다. SwiftUI 앱은 Sparkle을 통해 6시간 간격으로 확인하며 절전, 오프라인, 권한 상태에 따라 설치 시점이 달라집니다.

1. 배포용 Mac에서 변경 사항을 검토하고 build.sh의 CFBundleVersion을 이전보다 큰 정수로, CFBundleShortVersionString을 새 버전으로 수정합니다. 앱 식별자와 업데이트 공개 키는 유지합니다.
2. `./test.sh`와 `python3 MCP/test_mcp.py`를 실행합니다. 등록된 환경에서 `node Cloud/test.mjs`로 서버 변경도 확인합니다.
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
