# Optional native iPhone client

The SwiftUI project uses iOS 17 or later, native controls and Charts. It talks to the same local HTTPS server as the Home Screen app. Use the PC’s reserved private IPv4 address, a trusted certificate for that address and a fresh pairing code. Manage all paired phones from the web dashboard.

Live View supports zoom, quality selection and a visible sharing session on the Windows PC. The native client and the web app use the same child-specific sharing preference. Ending a view or leaving the app clears the image. Family PC keeps no frame archive.

## Choosing how to use it

- **Home Screen app.** This is the simplest option without a Mac or developer account. Open the PC’s trusted HTTPS address in Safari, use Share → Add to Home Screen and enable Open as Web App. Launch it from the Home Screen before pairing. See [Apple's instructions](https://support.apple.com/guide/iphone/open-as-web-app-iphea86e5236/ios).
- **Personal testing.** Open FamilyPC.xcodeproj in Xcode, choose a unique bundle identifier, sign in with an Apple Account and select a Personal Team under Signing & Capabilities. Choose a connected iPhone and use automatic signing. The free provisioning profile expires in seven days and requires another build and installation. See [Apple’s developer account guide](https://developer.apple.com/help/account/basics/about-your-developer-account/).
- **TestFlight.** The [Apple Developer Program](https://developer.apple.com/programs/enroll/) costs US$99 a year in the US. A signed distribution build and App Store Connect setup are still needed. [TestFlight builds](https://developer.apple.com/help/app-store-connect/test-a-beta-version/testflight-overview/) expire after 90 days. Keep distribution credentials outside the repository.

The manual [compile check](https://github.com/DovieW/family-pc/actions/runs/50675247554) built and linked the native app with signing disabled on a hosted Mac. It did not install or launch the app. An unsigned build cannot be installed directly on an ordinary iPhone. Windows package signing and TLS trust do not sign an iPhone app.
