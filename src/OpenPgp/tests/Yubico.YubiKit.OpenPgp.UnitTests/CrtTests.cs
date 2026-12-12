// Copyright 2026 Yubico AB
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

namespace Yubico.YubiKit.OpenPgp.UnitTests;

public class CrtTests
{
    [Fact]
    public void OrdinarySlots_AreEmptyTemplates()
    {
        Assert.Equal(new byte[] { 0xB6, 0x00 }, Crt.Sig.ToArray());
        Assert.Equal(new byte[] { 0xB8, 0x00 }, Crt.Dec.ToArray());
        Assert.Equal(new byte[] { 0xA4, 0x00 }, Crt.Aut.ToArray());
    }

    [Fact]
    public void Att_NestsKeyReference81InsideB6()
    {
        Assert.Equal(new byte[] { 0xB6, 0x03, 0x84, 0x01, 0x81 }, Crt.Att.ToArray());
    }
}