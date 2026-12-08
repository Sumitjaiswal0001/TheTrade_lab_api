import re
import subprocess

# 1. Load HTML positions
with open(r'C:\Users\sumit\OneDrive\Desktop\ReportHistory-264597.html', 'r', encoding='utf-16', errors='ignore') as f:
    text = f.read()

pos_match = re.search(r'<b>Positions</b>(.*?)<b>Orders</b>', text, re.DOTALL)
positions = []
if pos_match:
    pos_html = pos_match.group(1)
    rows = re.findall(r'<tr[^>]*>([\s\S]*?)</tr>', pos_html)
    for r in rows:
        cells = [re.sub(r'<[^>]+>', '', c).strip() for c in re.findall(r'<t[dh][^>]*>([\s\S]*?)</t[dh]>', r)]
        if len(cells) >= 13 and cells[0] != 'Time':
            positions.append({
                'pos_id': cells[1],
                'symbol': cells[2],
                'volume': float(cells[5].replace(' ', '')),
                'open_price': float(cells[6].replace(' ', '')),
                'close_price': float(cells[10].replace(' ', '')),
                'commission': float(cells[11].replace(' ', '')),
                'swap': float(cells[12].replace(' ', '')),
                'profit': float(cells[13].replace(' ', ''))
            })

print(f'Total HTML positions: {len(positions)}')

# 2. Get DB closed trades
res = subprocess.check_output(
    ['sqlcmd', '-S', '.\\SQLEXPRESS01', '-d', 'MyTradeLab', '-h', '-1', '-W', '-s', '|', '-Q',
     'SET NOCOUNT ON; SELECT TradeId, Volume, OpenPrice, ClosePrice, NetProfit FROM Trade WHERE TradingAccountId = 8 AND ClosePrice IS NOT NULL ORDER BY TradeId;'],
    text=True
)

db_trades = []
for line in res.strip().split('\n'):
    if line.strip():
        parts = [p.strip() for p in line.split('|')]
        if len(parts) >= 5:
            db_trades.append({
                'trade_id': int(parts[0]),
                'volume': float(parts[1]),
                'open_price': float(parts[2]),
                'close_price': float(parts[3]),
                'profit': float(parts[4])
            })

print(f'Total DB trades: {len(db_trades)}')

matches = 0
sql_updates = []
for i in range(len(db_trades)):
    dt = db_trades[i]
    hp = positions[i]
    # Check if profit matches
    if abs(dt['profit'] - hp['profit']) < 0.01:
        matches += 1
        comm = hp['commission']
        swap = hp['swap']
        # MT5 NetProfit is profit + commission + swap
        net_profit = hp['profit'] + comm + swap
        gross_profit = hp['profit'] if hp['profit'] > 0 else 0
        sql_updates.append(f"UPDATE Trade SET Commission = {comm}, Swap = {swap}, GrossProfit = {gross_profit}, NetProfit = {net_profit:.2f} WHERE TradeId = {dt['trade_id']};")

print(f'Matched: {matches} / {len(db_trades)}')

with open('scripts/update_trades_reconcile.sql', 'w') as f:
    f.write('\n'.join(sql_updates))
print(f'Wrote {len(sql_updates)} updates to scripts/update_trades_reconcile.sql')
