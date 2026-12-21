# Device Discovery Guarantees

What the SDK's composite device discovery does and does not guarantee, per platform, and why.

The named tests below pin selected managed rules and fixture assertions. Scripted inputs establish
those rules separately from native ABI, physical identity, permissions, and installed-driver evidence.

Scope: grouping multiple USB interfaces (CCID/smart card, HID FIDO, HID OTP) of one physical
YubiKey into one `IYubiKey`, as performed by `FindYubiKeys.FindAllAsync` and
the platform's discovery path. See [Physical Device Model](physical-device-model.md) for the device model
itself, [Event-Driven Device Discovery](event-driven-device-discovery.md) for the monitoring
loop, and [Connection Ownership and Contention](connection-ownership-and-contention.md) for who may
hold which interface and what discovery does when one is already held.

## Desktop USB

The built-in Linux, Windows and macOS finders use `SequentialDiscovery`. The public finder filters results after grouping. Use `YubiKeyManager.FindAllAsync`
with an interface scope to restrict communication.

1. Enumerate allowed backends without opening HID report connections. Linux reads the stored report descriptor
   through sysfs and records the USB parent and HID instance. Windows reads ConfigMgr interface properties
   and looks up the device container for HID paths and integrated readers. macOS walks the IOService
   parents of each supported Yubico HID service to the nearest `IOUSBHostDevice`. Its registry entry ID
   links HID siblings for this attachment. It does not map a PC/SC reader. Missing mappings supply no link.
2. Link USB interfaces by a shared parent, a matching bus and device address on Linux, or a matching
   known serial. Reject a connected set with conflicting evidence or duplicate interface types. Never
   infer a match from a reader name, USB product ID or remaining slot count. PC/SC channel numbers have
   no assumed driver-specific encoding.
3. Read missing information sequentially in SmartCard, FIDO, OTP order. Recompute membership after
   successful reads. A complete serial-less answer still describes its group. Unresolved groups remain
   separate, so a count of results is not a count of physical devices.
4. A monitor reuses successful source answers only for an unchanged observation without invalidation.
   A hint invalidates routing and prevents a pending scan from committing stale results. A failed scan
   retains the last display. An unconfirmed binding can refuse an open without a public removal event.

Before a managed open, the registry checks every known member and the selected route. Even disjoint
groups can conflict. Two Linux HID routes can proceed independently only if both can validate distinct
USB parents and neither a shared bus and device address nor a known serial links them. Windows container
IDs and macOS USB ancestor IDs help group interfaces but cannot establish independent access. On those
platforms a managed USB open excludes other managed USB opens. A reader name
can be reassigned, so an integrated reader claims all managed USB even when the previous scan grouped it
with HID. A competing application gets `ConnectionInUseException`; discovery skips conflicting reads.
Cancellation does not release the claim. Native owners retain it until teardown proves release.

During FIDO identification, cancellation or deadline expiry can interrupt a pending receive. Discovery
uses its remaining read budget. Open-time serial verification allows five seconds for identification.
Both discard the connection on failure. A native operation or cleanup can outlast the deadline.
Ordinary application exchanges keep their response-drain rules.

On Linux the SDK checks an opened HID handle against USB identification and available physical-path evidence.
On all three platforms, the SDK checks any known serial on the opened connection before handing it
to the application. Missing or different serials fail the open. This costs an additional Management
read and can reject routes that cannot report a serial. When Management opens its own connection,
it can use that verification result for initialization. An explicit `GetDeviceInfoAsync` still queries
the device. Without a serial, the selection is attachment-only.
If the monitor suspends the selection during open, the SDK rejects the connection even if the monitor
confirms the view again before handoff. Neither paths nor serials authenticate a key. Rediscover after
removal or reconfiguration.

Switching from FIDO to OTP stalled identification for about three seconds on Linux with firmware 5.4.3.
The SDK uses the fast USB reclaim boundary (5.6.0) on all three platforms. On earlier release firmware,
sequential discovery and open-time serial verification pace prolonged response polling and may repeat the first read-only
OTP capabilities page once after the protocol's own response timeout and successful framing cleanup.
The SDK checks cancellation, the identification budget and evidence validity before repeating the read
on the same connection. It still requires a matching serial before handoff. This exception does not
apply to later pages, application commands, explicit live reads or transport errors.

## NFC selection

An NFC reader identifies a route, not the card presented to it. NFC observations stay separate from
USB. A connection can wait behind discovery on the same reader. If a monitor observed removal during
that wait, the old reference cannot open the next card. When discovery established a serial number,
the SDK reads Management information on the opened connection and rejects a missing or different
serial before handing it to the application. This costs an extra read even when the card did not change.
Without a serial, the SDK cannot detect a card swap that it did not observe. Rediscover after changing cards.

## G2: the epistemic bound

Two same-model keys can contribute complementary observations: a reader from one, FIDO and OTP from
the other. Together they look like one fully enabled key. The product ID and missing slot count cannot
distinguish that case from one key. Even when every other slot has a serial, an unidentified slot might
belong to a third key. Discovery keeps it separate until positive evidence connects it.

A serial match can link a reader to a FIDO interface whose parent also identifies its OTP sibling.
Discovery follows such links transitively, then checks every pair in the component. Conflicting known
serials, parents, locations, product IDs or repeated interface types disqualify the component. A new
scan can resolve the dispute. Missing evidence alone is not a contradiction. NFC readers stand alone.

For two USB keys with three visible interfaces each, a successful scan can need two reads with complete
parent mappings, three with one missing reader link, four with only HID pairs linked, or six without
topology. Those counts assume readable routes and matching serials where needed. A read can span
several protocol pages. A successful serial-less response still supplies metadata for its known group.

## Native discovery scheduling

`YubiKeyManager.FindAllAsync(interfaces, ...)` constructs only the requested backends. FIDO and OTP
share HID enumeration; excluded interfaces never contribute slots, membership or protocol reads.
`FindYubiKeys.Create().FindAllAsync(type, ...)` groups all interfaces before filtering the result.
Each standalone call starts fresh. A finder serializes scans and tracks unfinished native enumeration.
Across finders, built-in HID and PC/SC enumeration share four worker slots with discovery reads.
If enumeration cannot reserve a slot, the scan fails with `InvalidOperationException` rather than
queuing more work or reporting an empty device list. A running enumeration holds its slot until it returns.

PC/SC and HID enumeration start together. A timeout omits that backend from a standalone result.
A monitor instead fails the scan and keeps the last publication. A failed reader list is not an empty
list. While the published snapshot includes a reader, an unavailable PC/SC context also fails the monitored scan.

Sequential reads share five seconds after observation. Each non-OTP read gets at most three seconds
of the remainder. A busy route or saturated worker pool can leave metadata unknown. A canceled or
expired wait does not prove that native code returned. Checked teardown still owns the physical claim.
These are wait budgets, not an end-to-end completion deadline.

## Device identity and monitoring

`DeviceId` is a discovery identifier, not a persistent selection key. A single slot uses its interface
ID. A group can use a serial or topology identifier. The monitor correlates objects by their complete
member sets. It can retain the original object and its ID when a later scan adds metadata. A changed
attachment or contradicting serial can require removal and a new object even at the same paths.

The monitor can reuse successful source answers only across unchanged observations. If a reader is
unavailable, the monitor drops answers containing serials from the reuse cache to avoid linking stale
paths. It can still reuse serial-less HID metadata but must check the reader separately. A hint invalidates
the whole observation because a change on one transport can affect sibling membership. The feed checks
the scan generation before applying any changes. A discarded scan cannot supply future answers or
change whether a reader census is required. The monitor withholds an unavailable reader and can
retain a compatible previous USB group with opens suspended until a later scan confirms it.
An unavailable NFC reader can result in `DeviceRemoved`.

Use a known serial for durable selection. Neither firmware nor a model name identifies a key. Monitor
hints can be lost, and a same-path substitution between observations can be indistinguishable. Cached
properties perform no I/O; an explicit live read is required to confirm current configuration.
In-process claims do not exclude another process or protect raw transport access.

## Firmware note: CCID is not independently switchable on 5.8.0+

Measured on firmware 5.8.0: FIDO2 and U2F are exposed over CCID as well as HID, so **disabling the
CCID-exclusive applications does not remove the CCID interface** while FIDO remains enabled. The
key continues to enumerate with its CCID interface present. Plan accordingly when reasoning about
reconfiguration: the enabled-capability set determines the USB PID, but the mapping is not one
application per interface.
