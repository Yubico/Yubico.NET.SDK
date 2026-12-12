// Copyright 2025 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License").
// You may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

namespace Yubico.YubiKit.Tests.Shared;

/// <summary>Published Curve25519 test vectors. Each access returns a new array, so callers may zero it.</summary>
public static class Curve25519TestVectors
{
    // RFC 8032 §7.1, test 1: Ed25519 seed.
    public static byte[] Ed25519Test1Seed => Convert.FromHexString("9D61B19DEFFD5A60BA844AF492EC2CC44449C5697B326919703BAC031CAE7F60");
    // RFC 8032 §7.1, test 1: public key.
    public static byte[] Ed25519Test1PublicKey => Convert.FromHexString("D75A980182B10AB7D54BFED3C964073A0EE172F3DAA62325AF021A68F707511A");
    // RFC 8032 §7.1, test 1: signature of the empty message.
    public static byte[] Ed25519Test1Signature => Convert.FromHexString("E5564300C360AC729086E2CC806E828A84877F1EB8E5D974D873E065224901555FB8821590A33BACC61E39701CF9B46BD25BF5F0595BBE24655141438E7A100B");
    // RFC 8032 §7.1, test 2: Ed25519 seed.
    public static byte[] Ed25519Test2Seed => Convert.FromHexString("4CCD089B28FF96DA9DB6C346EC114E0F5B8A319F35ABA624DA8CF6ED4FB8A6FB");
    // RFC 8032 §7.1, test 2: the one-byte message.
    public static byte[] Ed25519Test2Message => [0x72];
    // RFC 8032 §7.1, test 2: signature of the message.
    public static byte[] Ed25519Test2Signature => Convert.FromHexString("92A009A9F0D4CAB8720E820B5F642540A2B27B5416503F8FB3762223EBDB69DA085AC1E43E15996E458F3613D0F11D8C387B2EAEB4302AEEB00D291612BB0C00");
    // RFC 7748 §6.1: Alice's private key (little-endian, unclamped).
    public static byte[] X25519AlicePrivateKey => Convert.FromHexString("77076D0A7318A57D3C16C17251B26645DF4C2F87EBC0992AB177FBA51DB92C2A");
    // RFC 7748 §6.1: Alice's public key.
    public static byte[] X25519AlicePublicKey => Convert.FromHexString("8520F0098930A754748B7DDCB43EF75A0DBF3A0D26381AF4EBA4A98EAA9B4E6A");
    // RFC 7748 §6.1: Bob's public key.
    public static byte[] X25519BobPublicKey => Convert.FromHexString("DE9EDB7D7B7DC1B4D35B61C2ECE435373F8343C85B78674DADFC7E146F882B4F");
    // RFC 7748 §6.1: the shared secret K.
    public static byte[] X25519SharedSecret => Convert.FromHexString("4A5D9D5BA4CE2DE1728E3BF480350F25E07E21C947D19E3376F09B3C1E161742");
}
