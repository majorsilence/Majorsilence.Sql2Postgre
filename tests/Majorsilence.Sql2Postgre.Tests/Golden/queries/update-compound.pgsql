UPDATE shop.order_line
SET qty = order_line.qty + 1, unit_price = order_line.unit_price * 2
WHERE order_id = 1;
