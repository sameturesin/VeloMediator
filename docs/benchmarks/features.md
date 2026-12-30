# What the newer features cost

Measured on 2026-12-30 on a shared 4-core cloud machine (Intel Xeon 2.10 GHz, Ubuntu 24.04, .NET 10.0.16), with the code of `1.0.0-preview.4`. The page on [the core and the older features](preview-4.md) answers whether anything became slower. This one answers: **what do I pay for a new feature when I switch it on?**

Each number is the median of 5 processes, with the range beside it. The machine is not steady: compare within one table, and do not read small differences as facts.

## Without a database

Each row sends one scoped request whose handler returns at once, or reads one stream.

| Scenario | Code | Median | Range | Allocated |
|---|---|---:|---:|---:|
| Feature switch | No behavior | 207 ns | 202 to 223 | 400 B |
| Feature switch | A check by hand in the handler | 265 ns | 259 to 288 | 424 B |
| Feature switch | `[RequireFeature]` | 324 ns | 316 to 397 | 448 B |
| Caching with a tag, response found | No behavior | 198 ns | 196 to 208 | 400 B |
| Caching with a tag, response found | One server | 499 ns | 485 to 518 | 624 B |
| Caching with a tag, response found | Several servers with a shared cache | 697 ns | 681 to 735 | 880 B |
| Stream of 100 items | No behavior | 2.7 µs | 2.2 to 2.7 | 488 B |
| Stream of 100 items | `StreamLoggingBehavior` | 13.2 µs | 12.8 to 13.9 | 904 B |
| Stream of 100 items | `StreamTimeoutBehavior` | 11.4 µs | 10.9 to 12.4 | 904 B |
| Query as a tool of an AI model | `Send` | 186 ns | 174 to 229 | 368 B |
| Query as a tool of an AI model | `AIFunction.InvokeAsync` | 2.0 µs | 1.6 to 2.9 | 2448 B |

- A behavior for streams adds about 0.1 µs for each item. What it allocates does not grow with the number of items.
- The call as a tool contains reading the arguments from JSON and writing the answer. A call to a model takes far longer.

## A command that saves one row

The database runs in a container on the same machine.

| Database | Code | Median | Range | Allocated |
|---|---|---:|---:|---:|
| PostgreSQL | `TransactionBehavior` | 1.51 ms | 1.20 to 2.03 | 81 KB |
| PostgreSQL | and an audit row by hand | 2.46 ms | 1.88 to 3.12 | 156 KB |
| PostgreSQL | and the audit table | 2.57 ms | 2.04 to 3.36 | 163 KB |
| PostgreSQL | and an outbox message | 1.91 ms | 1.50 to 2.49 | 101 KB |
| PostgreSQL | and an ordered outbox message | 2.23 ms | 1.74 to 2.97 | 114 KB |
| SQL Server | `TransactionBehavior` | 3.14 ms | 2.62 to 3.76 | 120 KB |
| SQL Server | and an audit row by hand | 5.09 ms | 4.29 to 5.92 | 235 KB |
| SQL Server | and the audit table | 5.14 ms | 4.42 to 5.96 | 241 KB |
| SQL Server | and an outbox message | 3.66 ms | 3.00 to 4.26 | 139 KB |
| SQL Server | and an ordered outbox message | 4.54 ms | 3.64 to 5.17 | 156 KB |

The audit table is written after the command in a second transaction, so that failures are recorded too. That second transaction is what costs the time, by hand as well.

## Ordered delivery

A full outbox is emptied by one application with parallelism 16: 2,000 messages, or 500 with one key. Messages per second:

| Database | Messages | Median | Range |
|---|---|---:|---:|
| PostgreSQL | without a key | 835 | 712 to 886 |
| PostgreSQL | 100 keys | 678 | 562 to 794 |
| PostgreSQL | one key | 89 | 79 to 118 |
| SQL Server | without a key | 448 | 364 to 549 |
| SQL Server | 100 keys | 431 | 249 to 486 |
| SQL Server | one key | 76 | 61 to 82 |

**With one key, messages go one after the other**, so parallelism does not help. Choose a key that splits the work, such as the number of the order.

### What this measurement found

In the first series, PostgreSQL delivered only 62 to 68 messages per second with 100 keys in three of five runs. The search for the earlier messages of a key read the whole table for each waiting message, because PostgreSQL planned it with statistics from before the messages came. The query now names the index order, so a bad guess no longer leads to this plan ([ADR 0023](../adr/0023-outbox-user-and-order.md)). To compare, the statistics were taken while all messages had one key, and not renewed:

| PostgreSQL, 100 keys, old statistics | Median | Range | Processes |
|---|---:|---:|---:|
| `1.0.0-preview.4` | 42 | 39 to 51 | 4 |
| This version | 688 | 667 to 948 | 5 |

The PostgreSQL rows of the table above are from after this correction, those of SQL Server are from before; its query did not change. With fresh statistics we measured no clear difference between the two versions.

## Not measured

Recurring commands, because they run by a schedule. Several application instances, a database over a network, and .NET 11.

## Repeat it

```shell
export VELOMEDIATOR_TEST_POSTGRESQL="..."   # connection strings without a database
export VELOMEDIATOR_TEST_SQLSERVER="..."
benchmarks/run-addons.sh 5
```
