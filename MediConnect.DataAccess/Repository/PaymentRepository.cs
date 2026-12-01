using MediConnect.DataAccess.Repository.IRepository;
using MediConnect.Models.Models;
using Microsoft.EntityFrameworkCore;
using Stripe;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MediConnect.DataAccess.Repository
{
    public class PaymentRepository : Repository<Payment>, IPaymentRepository
    {
        private readonly ApplicationDbContext _db;
        public PaymentRepository(ApplicationDbContext db) : base(db)
        {
            _db = db;
        }

        public async Task UpdateAsync(Payment payment)
        {
            var objFromDb = await _db.Payments.FirstOrDefaultAsync(
                c => c.Id == payment.Id);

            if (objFromDb != null)
            {
                objFromDb.PaymentStatus = payment.PaymentStatus;
                objFromDb.SessionId = payment.SessionId;
                objFromDb.PaymentIntentId = payment.PaymentIntentId;
            }
        }
    }
}
