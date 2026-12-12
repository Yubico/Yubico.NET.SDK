# Public API convention tests

`PublicApi` is a test-only cross-module convention project. It references shipping SDK assemblies to verify
shared applet and facade API shapes, and scans the source under `src/` to check that every logger category is
a full type name. It produces no shipping assembly or package.

Run it with:

```bash
dotnet toolchain.cs -- test --project PublicApi
```
