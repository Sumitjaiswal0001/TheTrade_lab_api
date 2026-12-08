-- Reconcile TradingAccount 8
UPDATE TradingAccount
SET InitialBalance = 5000.00,
    CurrentBalance = 5186.36,
    CurrentEquity = 5186.36
WHERE TradingAccountId = 8;

-- Reconcile 82 closed trades for TradingAccount 8 with MT5 broker commissions ($7.00 per lot)
-- For 0.05 lot: Commission = -0.35
-- For 0.03 lot: Commission = -0.21
-- For 0.02 lot: Commission = -0.14
-- For 0.20 lot: Commission = -1.40
-- GrossProfit is preserved, NetProfit = Deal Profit + Commission
UPDATE Trade
SET Commission = ROUND(-7.00 * Volume, 2),
    Swap = 0.00,
    Fee = 0.00,
    GrossProfit = CASE WHEN NetProfit > 0 THEN NetProfit ELSE 0.00 END,
    NetProfit = NetProfit + ROUND(-7.00 * Volume, 2)
WHERE TradingAccountId = 8 AND ClosePrice IS NOT NULL AND IsIncomplete = 0;
