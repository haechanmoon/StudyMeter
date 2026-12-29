#!/bin/zsh
set -eu
cd "$(dirname "$0")"
mkdir -p build/modules
swiftc -module-cache-path build/modules -swift-version 5 -target "$(uname -m)-apple-macosx15.0" Sources/{Core,Timing,AppChoices,MeasurementHealth,MeasurementLaunch,Sensors,CameraCheck,StudyOCR,WindowStudy,SiteRules,FriendExchange,StudyStartAlerts,StudyProgress,StudyAnalytics,StudyTier,StudyRanks,StudyTrends,WeeklyStudy,ChatTitles,ChatWindow}.swift Tests/*.swift -o build/tests
./build/tests
swiftc -module-cache-path build/modules -swift-version 5 -target "$(uname -m)-apple-macosx15.0" -parse-as-library Sources/{Core,SiteRules,FriendExchange,StudyStartAlerts,Friends}.swift Tools/SyncChecks.swift -o build/sync-checks
./build/sync-checks
