---
uid: OtpConfigConcepts
---

<!-- Copyright 2021 Yubico AB

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License. -->

# Configuration concepts

[!INCLUDE [V1 SDK notice](../../includes/v1-sdk-notice.md)]

The articles in this section cover the four OTP application configurations, as well as
the [NDEF (NFC Data Exchange Format) tag](xref:OtpNdef):

- [Yubico OTP](xref:OtpYubicoOtp)
- [Initiative for Open Authentication HMAC-based OTP (OATH HOTP)](xref:OtpHotp)
- [Static password](xref:OtpStaticPassword)
- [Challenge-response (using the HMAC-SHA1 or Yubico OTP algorithms)](xref:OtpChallengeResponse)

The purpose of these articles is to convey the following information:

- what each configuration is and how it works
- YubiKey nuances related to each configuration
- an overview of the SDK functionality in each area
- intended applications and limitations of each configuration

These articles build on the topics discussed in the [OTP application concepts section](xref:OtpAppConcepts). You may
find it helpful to refer back to that section as you develop an understanding of the configurations.
