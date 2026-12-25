# Outbox sample

A payment that is made once although it is requested twice, and a receipt that is sent if, and only if, the payment was saved. It needs PostgreSQL:

```shell
docker run -d --name outbox-sample -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:17-alpine
dotnet run --project samples/OutboxSample
```

The program deletes and creates the database `outbox_sample` on that server. Another connection string can be given as an argument.
