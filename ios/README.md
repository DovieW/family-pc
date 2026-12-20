# Optional native iPhone client

This SwiftUI client shares the PC's local HTTPS API with the Home Screen web app. It uses iOS 17 or later and Apple's native controls and Charts. It expects the PC's reserved private IPv4 address and a trusted server certificate for that address. Pair with a new code. Use the web dashboard to manage all paired phones.

Open FamilyPC.xcodeproj in Xcode and select a unique bundle identifier and development team before any device build. The manual compile check builds an unsigned app with preinstalled Xcode and does not install or launch it. An unsigned build cannot be installed directly on an ordinary iPhone. Apple signing is a separate step. For an installation without a Mac, use the Home Screen dashboard.

[Apple developer account guide](https://developer.apple.com/help/account/basics/about-your-developer-account/)
