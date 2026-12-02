---
title: 制作材料
path: /wiki/zh/items/materials/
checked: 1.3.16
sources: Scripts/Core/GameConfig.cs, Scripts/Locations/DungeonLocation.cs, Scripts/Systems/OldGodBossSystem.cs, Scripts/Data/OldGodsData.cs, Scripts/Locations/MagicShopLocation.cs, Scripts/Locations/InnLocation.cs, Scripts/Locations/BaseLocation.cs, Scripts/Systems/ArtifactSystem.cs, Scripts/Systems/MetaProgressionSystem.cs
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | none
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | 新的克制附魔蚀日、裂石与弑神会消耗此前毫无用处的枯萎心瓣和铁之审判链环，以及其他材料。
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | 与诺克图拉结盟会交出暗影王冠。
---
共有 8 种制作材料。它们只在地牢中掉落，每种各有自己的楼层区间，1 到 19 层不会掉落任何材料。魔法商店将其用于最高级的[附魔](/wiki/zh/items/enchanting/)，旅店的训练大师将其用于最后的属性训练。材料不占背包槽位。

## 列出你的材料

在任何地方输入 `/materials`（或 `/mats`、`/mat`、`/m`），即可列出你持有的每种材料、数量及其掉落楼层。

## 按楼层划分的制作材料

{{table:materials}}

## 材料掉落几率

材料只能在其区间内的楼层掉落。当两个区间重叠时，会在该楼层掉落的材料中随机选取。难度不会改变这些几率。

- 击败普通怪物的房间战斗胜利：{{percent:MaterialDropChanceRegular}}% 几率获得 1 份材料。
- 含小首领的房间战斗胜利：{{percent:MaterialDropChanceMiniBoss}}% 几率获得 1 份材料。
- 首领房间战斗胜利：必定获得某种材料的 {{balance:MaterialDropCountBossMin}} 或 {{balance:MaterialDropCountBossMax}} 份。这是唯一必定掉落的来源。
- 开出宝藏的宝箱：{{percent:MaterialDropChanceTreasure}}% 几率获得 1 份材料。
- 击败或拯救的旧神：获得 2 份该神自己的材料，若该神所在楼层为 50 层或更深，还会获得 1 个海洋之心。下面的剧透会列出每位神的材料。

## 各种材料

### 猩红战碎片（crimson shards）

猩红战碎片在 20 到 35 层掉落。它唯一的用途是凤凰之火附魔，需要 1 个猩红战碎片和 1 个渐逝星光尘。

### 枯萎心瓣

枯萎心瓣在 35 到 50 层掉落。克制附魔会消耗它：克制奥雷利安的蚀日需要 2 个，外加 2 个渐逝星光尘；克制曼威的弑神需要 1 个，外加 2 个曼威之眼、1 个海洋之心和 1 个铁之审判链环。没有训练需要它。

### 铁之审判链环

铁之审判链环在 50 到 65 层掉落。克制附魔会消耗它：克制泰拉沃克的裂石需要 2 个，外加 2 个泰拉沃克的心石；克制曼威的弑神需要 1 个，外加 2 个曼威之眼、1 个海洋之心和 1 个枯萎心瓣。没有训练需要它。

### 暗影丝线

暗影丝线在 60 到 75 层掉落。传奇附魔需要 1 个，外加 1 个海洋之心；霜咬需要 1 个，外加 1 个渐逝星光尘。

### 渐逝星光尘

渐逝星光尘在 75 到 90 层掉落。神话附魔单独需要 1 个；凤凰之火需要 1 个，外加 1 个猩红战碎片；霜咬需要 1 个，外加 1 个暗影丝线。克制奥雷利安的蚀日需要 2 个，外加 2 个枯萎心瓣。

### 泰拉沃克的心石

泰拉沃克的心石在 85 到 100 层掉落。神铸附魔需要 1 个，外加 1 个曼威之眼。克制泰拉沃克的裂石需要 2 个，外加 2 个铁之审判链环。

### 曼威之眼

曼威之眼在 95 到 100 层掉落。神铸附魔需要 1 个，外加 1 个泰拉沃克的心石；旅店某项属性的第 5 次属性训练需要 1 个，外加 1 个海洋之心。克制曼威的弑神需要 2 个，外加 1 个海洋之心、1 个枯萎心瓣和 1 个铁之审判链环。

### 海洋之心

海洋之心在 50 到 100 层掉落，是区间最广的材料。传奇附魔需要 1 个，外加 1 个暗影丝线；旅店某项属性的第 4 次属性训练需要 1 个，第 5 次需要 1 个，外加 1 个曼威之眼。克制曼威的弑神需要 1 个，外加 2 个曼威之眼、1 个枯萎心瓣和 1 个铁之审判链环。50 层或更深处的每位旧神也会留下 1 个。

## 消耗材料

附魔会消耗其列出的每种材料的数量：大多数各需 1 个，克制附魔某些材料需 2 个。材料在你付款时消耗，早于第 4 次或第 5 次附魔的失败判定，因此失败的附魔仍会消耗它们。见[附魔](/wiki/zh/items/enchanting/)。

旅店的训练大师（W）对每项属性出售 5 次 +1。某项属性的第 4 次训练还需要 1 个海洋之心，第 5 次需要 1 个海洋之心和 1 个曼威之眼。见[旅店](/wiki/zh/world/rest/)。

## 旧神奖励

{{table:old-god-rewards}}

:::spoiler 剧透：神器如何运作
你击败或拯救的每位旧神都会交出一件神器，但曼威例外，他不给任何神器；与诺克图拉结盟也会交出她的神器；当你持有其余六件后，第七件神器便会出现。神器的赋予是永久的，且只获得一次。神器上的智力加成会以一半感知、一半敏捷的形式赋予，全属性加成会提高力量、防御、体力、灵巧、魅力、敏捷和感知；表格显示你实际获得的数值。后续轮回的神器猎手加成会将每次赋予乘以 1.5。
:::
