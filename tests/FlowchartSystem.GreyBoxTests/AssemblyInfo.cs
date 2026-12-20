// 灰盒测试共享同一 PostgreSQL 测试库、权限矩阵缓存与可控时钟，因此串行执行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
