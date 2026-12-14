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

## Get protocol version

[!INCLUDE [V1 SDK notice](../../../includes/v1-sdk-notice.md)]

### Inner command APDU info

| CLA | INS | P1 | P2 |    Lc    |   Data   |    Le    |
|:---:|:---:|:--:|:--:|:--------:|:--------:|:--------:|
| 00  | 03  | 00 | 00 | (absent) | (absent) | (absent) |

### Response APDU info

Total Length: *variable + 2*\
Data Length: *variable*

|  Data  | SW1 | SW2 |
|:------:|:---:|:---:|
| *data* | 90  | 00  |

The data is a byte array, where each byte is an ASCII character. Together they form a
string describing the version. This is not NULL-terminated. For example, the return data
can be the following six bytes.

```txt
  0x55 32 46 5F 56 32
```

These are the ASCII values for "U2F_V2"  
