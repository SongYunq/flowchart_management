// 黑盒测试共享同一个测试库与全局角色权限矩阵（A4 用例会临时改动并恢复），因此串行执行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
