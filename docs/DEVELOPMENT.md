# Development

```sh
make dev    # the stack with your code mounted (dotnet watch), plus the Vite dev server
make test   # the test suite, in the .NET SDK image; GitHub Actions runs it on every push to main
make format # the C# style of App/ and Tests/, in the same image
make exec "migrate:rollback --steps=2"   # any Tower command, quoted when it has options
make sdk    # regenerate the OpenAPI document and the frontend client, in the .NET SDK image (no stack needed)
```

The backend is built on [cube-cs](https://github.com/yonis-savary/cube-cs), the C# port of
[Cube](https://github.com/yonis-savary/cube), a submodule in `lib/cube` (`git submodule update --init`). No .NET is
needed on your machine: the stack, the tests and the client generation run in its Docker images. The architecture, the
decisions behind it and what is planned are described in [ARCHITECTURE.md](../ARCHITECTURE.md) (in French).

| Part | Stack |
|---|---|
| Backend | C# on .NET 10, cube-cs, MySQL |
| Frontend | Vue 3, PrimeVue, a client generated from the OpenAPI document |
| Connector | Python, shipped as a single zipapp |
| Real time | WebSocket |
