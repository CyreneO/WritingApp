# 离线日历资料

`Qingming.txt` 从 1901 至 2100 年按公历年顺序排列。每个数字是当年四月的清明日期，每行记录十年。构建时嵌入程序。

逐年资料来自香港天文台公历与农历纯文字对照表。每年下载官方 UTF-8 文本，抽取节气列为“清明”的唯一日期，核对该日位于四月，再记下日号。1901 年 1 月 1 日至 2 月 18 日的农历补值也取自同一年度对照表。[香港天文台公历与农历对照表](https://www.hko.gov.hk/tc/gts/time/conversion.htm) · [1901 年文本](https://www.hko.gov.hk/tc/gts/time/calendar/text/files/T1901c.txt)

其余农历使用 .NET 的 `ChineseLunisolarCalendar`。完整离线资料覆盖公历 1901 至 2100 年。范围外继续显示日记、用户事件和按公历规则生成的节日，农历或清明资料缺失时在日期详情提示。[微软农历类说明](https://learn.microsoft.com/en-us/dotnet/api/system.globalization.chineselunisolarcalendar?view=net-10.0)
