# estoq.EncryptionSpike

Throwaway spike for [[encryption]]. Checks SQLite3 Multiple Ciphers with EF Core 10 and a DPAPI key, then benchmarks encrypted vs plain on 1M `stock_movements` rows.

```
dotnet run -c Release --project spike/estoq.EncryptionSpike -- 1000000
```

Databases are created in `%TEMP%` and deleted at the end. Not part of `estoq.sln` and not referenced by the app. Results: `docs/technical/encryption.md`.
