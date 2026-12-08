import urllib.request
import json
import ssl
import subprocess
import re

ctx = ssl.create_default_context()
ctx.check_hostname = False
ctx.verify_mode = ssl.CERT_NONE

BASE_URL = 'https://localhost:44302'

def run_sql(query):
    cmd = ['sqlcmd', '-S', '.\\SQLEXPRESS01', '-d', 'MyTradeLab', '-h', '-1', '-W', '-s', '|', '-Q', f'SET NOCOUNT ON; {query}']
    out = subprocess.check_output(cmd, text=True)
    rows = []
    for line in out.strip().split('\n'):
        if line.strip():
            rows.append([c.strip() for c in line.split('|')])
    return rows

print("=== AUDIT TASK A: TRADING DATA CORRECTNESS ===")
# 1. TradingAccount check
acc_rows = run_sql("SELECT TradingAccountId, AccountNumber, Broker, InitialBalance, CurrentBalance, CurrentEquity FROM TradingAccount WHERE TradingAccountId = 8;")
print("Account 8:", acc_rows)

# 2. Trade table summary
trade_summary = run_sql("""
SELECT 
    COUNT(*) AS TotalTrades,
    SUM(CASE WHEN IsIncomplete = 0 AND ClosePrice IS NOT NULL THEN 1 ELSE 0 END) AS ClosedTrades,
    SUM(CASE WHEN IsIncomplete = 1 THEN 1 ELSE 0 END) AS IncompleteDeals,
    SUM(CASE WHEN IsIncomplete = 0 AND ClosePrice IS NOT NULL THEN GrossProfit ELSE 0 END) AS TotalGrossProfit,
    SUM(CASE WHEN IsIncomplete = 0 AND ClosePrice IS NOT NULL THEN Commission ELSE 0 END) AS TotalCommission,
    SUM(CASE WHEN IsIncomplete = 0 AND ClosePrice IS NOT NULL THEN NetProfit ELSE 0 END) AS TotalNetProfit,
    SUM(CASE WHEN IsIncomplete = 0 AND GrossProfit > 0 THEN 1 ELSE 0 END) AS WinTrades,
    SUM(CASE WHEN IsIncomplete = 0 AND GrossProfit = 0 THEN 1 ELSE 0 END) AS LossTrades
FROM Trade WHERE TradingAccountId = 8;
""")
print("Trade Table Summary:", trade_summary)

# 3. Duplicate detection & idempotency check
dup_check = run_sql("""
SELECT TicketId, COUNT(*) AS Cnt 
FROM Trade 
WHERE TradingAccountId = 8 AND TicketId IS NOT NULL 
GROUP BY TicketId 
HAVING COUNT(*) > 1;
""")
print(f"Duplicate Tickets found: {len(dup_check)}")

# 4. Check Mt5Deals, Mt5Orders, Mt5Positions tables
deal_cnt = run_sql("SELECT COUNT(*) FROM Mt5Deal;")
order_cnt = run_sql("SELECT COUNT(*) FROM Mt5Order;")
pos_cnt = run_sql("SELECT COUNT(*) FROM Mt5Position;")
print(f"Mt5Deal count: {deal_cnt}, Mt5Order count: {order_cnt}, Mt5Position count: {pos_cnt}")

print("\n=== AUDIT TASK B: READ-ONLY BROKER INTEGRATION AUDIT ===")
# Search entire backend codebase for OrderSend, TradeRequest, OrderClose, PositionClose
grep_res = subprocess.run(
    ['powershell', '-Command', "Select-String -Path 'D:\\code\\MyTradeLab\\api\\*\\*.cs' -Pattern 'OrderSend|TradeRequest|order_send|OrderClose|Buy\\(|Sell\\(' -ErrorAction SilentlyContinue"],
    capture_output=True, text=True
)
print("Order execution grep results count:", len(grep_res.stdout.strip().split('\n')) if grep_res.stdout.strip() else 0)

print("\n=== AUDIT TASK C & D: API ENDPOINT VERIFICATION ===")
# ExcursionMetrics
req = urllib.request.Request(f'{BASE_URL}/api/Risk/ExcursionMetrics?tradingAccountId=8')
with urllib.request.urlopen(req, context=ctx) as res:
    data = json.loads(res.read().decode())
    excursions = data.get('Excursions', [])
    print(f"Excursions returned: {len(excursions)}")
    if excursions:
        print(f"Sample Excursion: TradeId={excursions[0]['TradeId']}, Symbol={excursions[0]['Symbol']}, PnL={excursions[0]['NetProfit']}, Open={excursions[0]['OpenPrice']}, Close={excursions[0]['ClosePrice']}")

# MonteCarlo
data = json.dumps({'TradingAccountId': 8, 'StartingBalance': 5000, 'Permutations': 10000}).encode()
req = urllib.request.Request(f'{BASE_URL}/api/Risk/MonteCarlo', data=data, headers={'Content-Type': 'application/json'})
with urllib.request.urlopen(req, context=ctx) as res:
    mc = json.loads(res.read().decode())
    print("Monte Carlo Success:", mc.get('Success'), "Data:", mc.get('Data'))

# Economic Calendar
req = urllib.request.Request(f'{BASE_URL}/api/Risk/EconomicCalendar')
with urllib.request.urlopen(req, context=ctx) as res:
    ec = json.loads(res.read().decode())
    print("Economic Calendar Success:", ec.get('Success'), "Events Count:", len(ec.get('Events', [])))
